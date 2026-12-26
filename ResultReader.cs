using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Orbit
{
    // Called only on explicit preview. Read the indexed event, never adjacent turns or tool output.
    internal static class ResultReader
    {
        const string Changed="会话记录已更新，请刷新后重试";
        const string Missing="本轮没有可预览的文字，请在 Codex 查看";
        const string Large="结果较长，请在 Codex 查看全文";
        const string Blocked="无法核实这条本地记录，请在 Codex 查看";
        const int MaxText=65536;
        static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);

        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern SafeFileHandle CreateFile(string path,int access,FileShare share,IntPtr security,FileMode mode,int flags,IntPtr template);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern uint GetFinalPathNameByHandle(SafeFileHandle file,StringBuilder path,uint length,uint flags);

        static string Resolved(SafeFileHandle handle)
        {
            if (handle.IsInvalid) throw new InvalidOperationException(Blocked);
            var path=new StringBuilder(1024);
            uint n=GetFinalPathNameByHandle(handle,path,(uint)path.Capacity,0);
            string value=path.ToString();
            if (n==0 || n>=path.Capacity || !Regex.IsMatch(value,@"^\\\\\?\\[A-Za-z]:\\")) throw new InvalidOperationException(Blocked);
            return value.TrimEnd('\\');
        }

        static string ExpectedPath(string file,string id)
        {
            string home=Meter.Home();
            if (!Regex.IsMatch(home,@"^[A-Za-z]:[\\/]") || new DriveInfo(home.Substring(0,1)).DriveType==DriveType.Network)
                throw new InvalidOperationException(Blocked);
            home=Path.GetFullPath(home).TrimEnd('\\');
            string root=home+@"\sessions\";
            if (!file.StartsWith(root,StringComparison.OrdinalIgnoreCase) || Path.GetFullPath(file)!=file)
                throw new InvalidOperationException(Blocked);
            var sub=file.Substring(root.Length);
            if (!Regex.IsMatch(sub,@"\A[0-9]{4}\\[0-9]{2}\\[0-9]{2}\\rollout-[^\\/:]+\.jsonl\z"))
                throw new InvalidOperationException(Blocked);
            var suffix=Regex.Match(sub,@"-([0-9a-fA-F-]{36})\.jsonl\z");
            if (suffix.Success && !string.Equals(suffix.Groups[1].Value,id,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException(Blocked);
            // The configured home itself may be a local junction. No redirects below it.
            string path=root.TrimEnd('\\');
            foreach (var part in sub.Split('\\')) {
                if ((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) throw new InvalidOperationException(Blocked);
                path=Path.Combine(path,part);
            }
            if ((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0) throw new InvalidOperationException(Blocked);
            using (var folder=CreateFile(home,0,FileShare.ReadWrite|FileShare.Delete,IntPtr.Zero,FileMode.Open,0x02000000,IntPtr.Zero))
                return Resolved(folder)+@"\sessions\"+sub;
        }

        static byte[] ReadAt(FileStream stream,long position,int length)
        {
            var bytes=new byte[length];
            stream.Position=position;
            for(int n=0;n<length;) {
                int count=stream.Read(bytes,n,length-n);
                if (count==0) throw new InvalidOperationException(Changed);
                n+=count;
            }
            return bytes;
        }

        // Only the compact Codex JSONL shape recognized by Meter. Refuse duplicate keys and nested lookalikes.
        static readonly Regex Header=new Regex(@"\A\{(?:""timestamp"":""[^""\\]+"",)?(?:""ordinal"":[0-9]+,)?""type"":""session_meta"",""payload"":\{");
        static readonly Regex Event=new Regex(@"\A\{""timestamp"":""([^""\\]+(?:Z|[+-][0-9]{2}:[0-9]{2}))""(?:,""ordinal"":[0-9]+)?,""type"":""event_msg"",""payload"":\{");
        const string JsonString=@"""(?>[^""\\\x00-\x1f]+|\\(?:[""\\/bfnrt]|u[0-9a-fA-F]{4}))*""";
        static readonly Regex Field=new Regex(@"\G""([a-zA-Z0-9_]+)"":("+JsonString+@"|true|false|null|-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?)");
        static readonly Regex Roots=new Regex(@"\G""(runtime_workspace_roots)"":(\[(?:"+JsonString+"(?:,"+JsonString+@")*)?\])");
        static Dictionary<string,string> Fields(string line,int at,bool header)
        {
            var result=new Dictionary<string,string>(StringComparer.Ordinal);
            while (at<line.Length) {
                var item=Field.Match(line,at);
                if (!item.Success && header) item=Roots.Match(line,at);
                if (!item.Success || result.Count>=64) break;
                result.Add(item.Groups[1].Value,item.Groups[2].Value);
                at+=item.Length;
                if (at==line.Length-2 && line[at]=='}' && line[at+1]=='}') return result;
                if (at>=line.Length || line[at++]!=',') break;
            }
            throw new InvalidOperationException(Blocked);
        }

        static void VerifyHeader(FileStream stream,ResultLocation record,string id)
        {
            // Read the known metadata prefix only, even when followed immediately by another event.
            var raw=ReadAt(stream,0,record.HeaderBytes);
            var header=Utf8.GetString(raw).TrimEnd('\r');
            int next=stream.ReadByte();
            if (next==',') {
                foreach (char ch in "\"base_instructions\":") if (stream.ReadByte()!=ch) throw new InvalidOperationException(Changed);
                header+="}}";
            } else if (next!='\n') throw new InvalidOperationException(Changed);
            var match=Header.Match(header);
            if (!match.Success) throw new InvalidOperationException(Blocked);
            var fields=Fields(header,match.Length,true);
            string sid,source;
            if (!fields.TryGetValue("id",out sid) || !string.Equals(sid,"\""+id+"\"",StringComparison.OrdinalIgnoreCase) ||
                !fields.TryGetValue("source",out source) || (source!="\"cli\"" && source!="\"vscode\"") || source!="\""+record.Source+"\"")
                throw new InvalidOperationException(Blocked);
        }

        static string Reply(byte[] bytes,DateTime completed)
        {
            var line=Utf8.GetString(bytes);
            var match=Event.Match(line);
            DateTimeOffset stamp;
            if (!match.Success || !DateTimeOffset.TryParseExact(match.Groups[1].Value,
                new[]{"yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK","yyyy-MM-dd'T'HH:mm:ssK"},CultureInfo.InvariantCulture,DateTimeStyles.None,out stamp) ||
                stamp.LocalDateTime!=completed) throw new InvalidOperationException(Changed);
            var fields=Fields(line,match.Length,false);
            string type,value;
            if (!fields.TryGetValue("type",out type) || type!="\"task_complete\"") throw new InvalidOperationException(Blocked);
            if (!fields.TryGetValue("last_agent_message",out value) || !value.StartsWith("\"")) throw new InvalidOperationException(Missing);
            // JavaScriptSerializer converts a quoted \/Date(...)\/ into a localized date by default.
            if (value.StartsWith("\"\\/",StringComparison.Ordinal)) value="\"/"+value.Substring(3);
            string text=new JavaScriptSerializer { MaxJsonLength=ResultLocation.MaxBytes }.Deserialize<string>(value);
            if (String.IsNullOrWhiteSpace(text)) throw new InvalidOperationException(Missing);
            if (text.Length>MaxText) throw new InvalidOperationException(Large);
            if (text.Any(c=>char.IsControl(c) && c!='\t' && c!='\n' && c!='\r')) throw new InvalidOperationException(Blocked);
            return text;
        }

        public static string Read(SessionItem session)
        {
            Guid id;
            if (session==null || session.Result==null || session.State!="本轮结束" || !session.Completed.HasValue ||
                session.ActivityTime!=session.Completed || !Guid.TryParseExact(session.Id,"D",out id) || id==Guid.Empty)
                throw new InvalidOperationException(Missing);
            var record=session.Result;
            if (record.Bytes>ResultLocation.MaxBytes) throw new InvalidOperationException(Large);
            if (record.HeaderBytes<=0 || record.HeaderBytes>2048 || record.HeaderBytes>=record.Offset ||
                record.Bytes<2 || record.Offset>record.Size-record.Bytes || record.Digest==null)
                throw new InvalidOperationException(Blocked);
            try {
                string expected=ExpectedPath(record.File,session.Id);
                using (var stream=new FileStream(record.File,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)) {
                    if (!String.Equals(Resolved(stream.SafeFileHandle),expected,StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException(Blocked);
                    if (stream.Length!=record.Size || File.GetLastWriteTimeUtc(record.File)!=record.Written) throw new InvalidOperationException(Changed);
                    VerifyHeader(stream,record,session.Id);
                    stream.Position=record.Offset-1;
                    if (stream.ReadByte()!='\n') throw new InvalidOperationException(Changed);
                    var bytes=ReadAt(stream,record.Offset,record.Bytes);
                    int tail=stream.ReadByte();
                    if (tail=='\r') tail=stream.ReadByte();
                    if (tail!=-1 && tail!='\n') throw new InvalidOperationException(Changed);
                    using (var hash=SHA256.Create())
                        if (!hash.ComputeHash(bytes).SequenceEqual(record.Digest)) throw new InvalidOperationException(Changed);
                    string reply=Reply(bytes,session.Completed.Value);
                    if (stream.Length!=record.Size || File.GetLastWriteTimeUtc(record.File)!=record.Written) throw new InvalidOperationException(Changed);
                    return reply;
                }
            }
            catch (InvalidOperationException e) {
                if (e.Message==Changed || e.Message==Missing || e.Message==Large || e.Message==Blocked) throw;
                throw new InvalidOperationException(Blocked);
            }
            catch (Exception) { throw new InvalidOperationException(Blocked); }
        }
    }
}
