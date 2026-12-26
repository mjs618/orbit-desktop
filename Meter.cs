using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Orbit
{
    internal sealed class SessionItem
    {
        public string Id, Project, State;
        public DateTime Updated;
        public DateTime? Completed, Started, ActivityTime;
        public ResultLocation Result;
    }

    // Keep a locator for this exact completion. No reply text is decoded or cached here.
    internal sealed class ResultLocation
    {
        internal const int MaxBytes=256*1024;
        internal readonly string File, Source;
        internal readonly long Offset, Size;
        internal readonly DateTime Written;
        internal readonly int Bytes, HeaderBytes;
        internal readonly byte[] Digest;

        internal ResultLocation(string file,string source,int headerBytes,long size,DateTime written,long offset,byte[] data,int start,int length)
        {
            File=file; Source=source; Size=size; Written=written; Offset=offset; Bytes=length;
            HeaderBytes=headerBytes;
            if (length<=MaxBytes) using (var hash=SHA256.Create()) Digest=hash.ComputeHash(data,start,length);
        }
    }

    internal sealed class MeterInfo
    {
        public double? FiveLeft, WeekLeft;
        public DateTime? FiveReset, WeekReset, SampleTime, LastCompletion;
        public int RecentSessions = -1;
        public bool HistoryPartial;
        public List<SessionItem> Sessions = new List<SessionItem>();
    }

    internal static class Meter
    {
        sealed class Record { public Event payload { get; set; } }
        sealed class Event { public Limits rate_limits { get; set; } }
        sealed class Limits { public string limit_id { get; set; } public Period primary { get; set; } public Period secondary { get; set; } }
        sealed class Period { public int window_minutes { get; set; } public double? used_percent { get; set; } public long? resets_at { get; set; } }
        sealed class Snapshot
        {
            public long Size;
            public DateTime Written;
            public bool Shallow;
            public string Id, Project, State;
            public DateTime? Completed, Sample, StateTime, Started;
            public Limits Quota;
            public ResultLocation Result;
        }

        // Keep parsed metadata only. Expiry is checked again on every call, even for unchanged files.
        static Dictionary<string,Snapshot> cache = new Dictionary<string,Snapshot>();
        // NTFS can retain an old LastWriteTime while a client keeps its writer open.
        struct Observation { public long Length; public DateTime Written, Grew; }
        static Dictionary<string,Observation> observed=new Dictionary<string,Observation>();
        static readonly byte[] EventStart = Encoding.ASCII.GetBytes(",\"type\":\"event_msg\",\"payload\":{\"type\":\"");
        static readonly byte[] Instructions = Encoding.ASCII.GetBytes(",\"base_instructions\":");
        static readonly Regex Prefix = new Regex("^\\{\"timestamp\":\"([^\"]+)\"(?:,\"ordinal\":[0-9]+)?$");
        static readonly Regex Cwd = new Regex("\"cwd\":(\"(?:[^\"\\\\]|\\\\.)*\")");

        static int Find(byte[] buffer, int start, int length, byte[] marker)
        {
            for (int i = start; i <= start + length - marker.Length; i++)
            {
                if (buffer[i] != marker[0]) continue;
                int j = 1;
                while (j < marker.Length && buffer[i+j] == marker[j]) j++;
                if (j == marker.Length) return i;
            }
            return -1;
        }

        static string Project(string header, JavaScriptSerializer json)
        {
            var match = Cwd.Match(header);
            if (!match.Success) return "本地会话";
            string path = json.Deserialize<string>(match.Groups[1].Value).Replace('/', '\\').TrimEnd('\\');
            if (path.StartsWith(@"\\?\")) path = path.Substring(4);
            if (!Regex.IsMatch(path, @"^[A-Za-z]:\\") ||
                Regex.IsMatch(path, @"^[a-z]:\\(?:Windows|Program Files(?: \(x86\))?|ProgramData)(\\|$)|^[a-z]:\\Users(?:\\[^\\]+)?$|\\AppData\\", RegexOptions.IgnoreCase))
                return "本地会话";
            var leaf = Path.GetFileName(path);
            return Regex.IsMatch(leaf, @"^(https?[-:]|www\.|\.{1,2}$)|[@\x00-\x1f\u202a-\u202e\u2066-\u2069]", RegexOptions.IgnoreCase)
                || leaf.Length > 80 ? "本地会话" : leaf;
        }

        internal static int HeaderLength(byte[] buffer,int n)
        {
            int line = Array.IndexOf(buffer,(byte)'\n',0,n);
            if (line >= 0) n = line;
            int cut = Find(buffer,0,n,Instructions);
            return cut<0 ? n : cut;
        }

        const int Page = 256*1024, HistoryLimit=100, CandidateLimit=1024, HeaderLimit=2048;
        static void Parse(FileStream stream, byte[] buffer, JavaScriptSerializer json, DateTimeOffset now, Snapshot data, ref byte[] extended, ref int budget,
            int historySlots=0,HashSet<string> historyIds=null)
        {
            bool history=historySlots>0;
            var cutoff=history ? now.AddDays(-7) : now.AddHours(-1);
            int headerBytes=HeaderLength(buffer,stream.Read(buffer,0,HeaderLimit));
            var header = Encoding.UTF8.GetString(buffer,0,headerBytes);
            if (!header.Contains("\"type\":\"session_meta\",\"payload\":{") ||
                !(header.Contains("\"source\":\"vscode\"") || header.Contains("\"source\":\"cli\""))) return;
            if (history && header.Contains("\"source\":{")) return;
            Guid id;
            var raw = Regex.Match(header, "\"id\":\"([a-fA-F0-9-]{36})\"").Groups[1].Value;
            data.Id = Guid.TryParseExact(raw,"D",out id) && id!=Guid.Empty ? id.ToString("D") : "";
            if (history && data.Id!="" && historyIds.Contains(data.Id)) { data.Id=null; return; }
            data.Project = Project(header,json);

            // History pays for every tail and reserves one page per remaining slot.
            // The live cache only charges its extra reads beyond the first page.
            int sizeLimit = Page;
            if (history) {
                int available=Math.Min(budget,Math.Max(Page,budget-(historySlots-1)*Page));
                sizeLimit=(int)Math.Min(stream.Length,Math.Min(8*Page,available));
                budget-=sizeLimit;
            } else if (budget>0 && stream.Length>Page) {
                sizeLimit=(int)Math.Min(stream.Length,Page+Math.Min(budget,7*Page));
                budget-=sizeLimit-Page;
            }
            if (sizeLimit>Page) {
                if (extended==null) extended=new byte[8*Page];
                buffer=extended;
            }
            // A burst of changed files can exhaust this pass. Retry shallow reads when budget returns.
            data.Shallow=sizeLimit<8*Page && sizeLimit<stream.Length;
            stream.Position = Math.Max(0, stream.Length - sizeLimit);
            long origin=stream.Position;
            bool partial = origin != 0;
            int end = stream.Read(buffer, 0, sizeLimit);
            bool earlierTurn = false;
            while (end>0 && !((history || data.Quota!=null) && earlierTurn && data.Completed.HasValue))
            {
                if (buffer[end-1]=='\n') { end--; continue; }
                int start = Array.LastIndexOf(buffer,(byte)'\n',end-1,end)+1;
                int size = end-start;
                end=start;
                if (size>0 && buffer[start+size-1]=='\r') size--;
                // An oversized unframed suffix may be a damaged file. Do not revive earlier status across it.
                if (size>Page && buffer[start]!='{') break;
                if (history && size>0 && data.State==null && (buffer[start]!='{' || buffer[start+size-1]!='}')) break;
                if ((partial && start==0) || size<2 || buffer[start]!='{' || buffer[start+size-1]!='}' || buffer[start+size-2]!='}') continue;
                int marker = Find(buffer,start,Math.Min(size,160),EventStart);
                if (marker<0) continue;
                int kind = marker+EventStart.Length;
                int stop = Array.IndexOf(buffer,(byte)'"',kind,Math.Min(24,start+size-kind));
                if (stop<0) continue;
                var prefix = Prefix.Match(Encoding.ASCII.GetString(buffer,start,marker-start));
                DateTimeOffset stamp;
                if (!prefix.Success || !DateTimeOffset.TryParse(prefix.Groups[1].Value,CultureInfo.InvariantCulture,DateTimeStyles.None,out stamp) ||
                    stamp>now) continue;
                // The final reply, tool calls and user messages are never decoded.
                string type=Encoding.ASCII.GetString(buffer,kind,stop-kind);
                if (stamp<cutoff) {
                    // A recent completion can belong to a longer task. Never cross the previous turn.
                    if (!earlierTurn && data.StateTime.HasValue && stamp.LocalDateTime<=data.StateTime) {
                        if (type=="task_started") data.Started=stamp.LocalDateTime;
                        if (type=="task_started" || type=="task_complete" || type=="turn_aborted") earlierTurn=true;
                    }
                    continue;
                }
                switch (type)
                {
                    case "task_complete":
                        if (data.State!=null) earlierTurn=true;
                        else if (data.Id!="") data.Result=new ResultLocation(stream.Name,
                            header.Contains("\"source\":\"vscode\"") ? "vscode" : "cli",
                            headerBytes,data.Size,data.Written,origin+start,buffer,start,size);
                        data.Completed = data.Completed ?? stamp.LocalDateTime;
                        data.State = data.State ?? "本轮结束";
                        break;
                    case "turn_aborted":
                        if (data.State!=null) earlierTurn=true;
                        data.State = data.State ?? "已中断";
                        break;
                    case "task_started":
                        if (!earlierTurn) data.Started=stamp.LocalDateTime;
                        earlierTurn=true;
                        goto case "user_message";
                    case "user_message": data.State = data.State ?? "近期更新"; break;
                    case "token_count":
                        if (history || data.Quota!=null || size>8192) continue;
                        try {
                            var record = json.Deserialize<Record>(Encoding.UTF8.GetString(buffer,start,size));
                            if (record==null || record.payload==null) continue;
                            var limits=record.payload.rate_limits;
                            if (limits==null || limits.limit_id!="codex") continue;
                            data.Quota=limits;
                            data.Sample=stamp.LocalDateTime;
                        }
                        catch (ArgumentException) {}
                        catch (InvalidOperationException) {}
                        catch (FormatException) {}
                        break;
                }
                if (data.State!=null && !data.StateTime.HasValue) data.StateTime=stamp.LocalDateTime;
            }
        }

        internal static string Home()
        {
            var home=Environment.GetEnvironmentVariable("CODEX_HOME");
            return String.IsNullOrWhiteSpace(home) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".codex") : home;
        }

        static SessionItem Item(FileInfo f,Snapshot data,DateTime since)
        {
            DateTime? done=data.Completed>since ? data.Completed : null;
            DateTime? activity=data.StateTime>since ? data.StateTime : null;
            return new SessionItem { Id=data.Id,Project=data.Project,State=activity.HasValue ? data.State : "近期更新",
                Updated=activity>f.LastWriteTime ? activity.Value : f.LastWriteTime,Completed=done,ActivityTime=activity,Result=done.HasValue && activity==done ? data.Result : null,
                Started=activity.HasValue && data.Started<=activity ? data.Started : null };
        }

        static IEnumerable<FileInfo> HistoryFiles(DirectoryInfo root,DateTimeOffset now,MeterInfo result)
        {
            for (int i=0;i<7;i++) {
                var folder=root;
                var date=now.AddDays(-i).ToString("yyyy/MM/dd",CultureInfo.InvariantCulture);
                foreach (var part in date.Split('/')) {
                    folder=new DirectoryInfo(Path.Combine(folder.FullName,part));
                    if (!folder.Exists) { folder=null; break; }
                    if ((folder.Attributes&FileAttributes.ReparsePoint)!=0) {
                        result.HistoryPartial=true;
                        folder=null;
                        break;
                    }
                }
                if (folder==null) continue;
                FileInfo[] files;
                try { files=folder.GetFiles("rollout-*.jsonl"); }
                catch (IOException) { result.HistoryPartial=true; continue; }
                catch (UnauthorizedAccessException) { result.HistoryPartial=true; continue; }
                foreach (var file in files) yield return file;
            }
        }

        // Independent one-shot snapshot. Never touch the live cache, quota or notification state.
        internal static MeterInfo History()
        {
            var result=new MeterInfo();
            try {
                var root=new DirectoryInfo(Path.Combine(Home(),"sessions"));
                if (!root.Exists || (root.Attributes&FileAttributes.ReparsePoint)!=0) {
                    result.HistoryPartial=true;
                    return result;
                }
                var now=DateTimeOffset.Now;
                var since=now.AddDays(-7);
                var files=HistoryFiles(root,now,result)
                    .Where(f=>f.LastWriteTimeUtc>=since.UtcDateTime && f.LastWriteTimeUtc<=now.UtcDateTime)
                    .OrderByDescending(f=>f.LastWriteTimeUtc).ThenBy(f=>f.FullName,StringComparer.OrdinalIgnoreCase)
                    .Take(CandidateLimit+1).ToArray();
                result.HistoryPartial|=files.Length>CandidateLimit;
                // 1024 headers at 2 KiB plus 30 MiB of tails. No read-ahead beyond the header budget.
                int budget=32*1024*1024-CandidateLimit*HeaderLimit;
                byte[] buffer=new byte[Page],extended=null;
                var unique=new HashSet<string>();
                var json=new JavaScriptSerializer { MaxJsonLength=8192 };
                foreach (var f in files.Take(CandidateLimit)) {
                    if (result.Sessions.Count>=HistoryLimit || budget<=0) { result.HistoryPartial=true; break; }
                    try {
                        if ((f.Attributes&FileAttributes.ReparsePoint)!=0) { result.HistoryPartial=true; continue; }
                        var data=new Snapshot { Size=f.Length,Written=f.LastWriteTimeUtc };
                        using (var stream=new FileStream(f.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete,HeaderLimit)) {
                            Parse(stream,buffer,json,now,data,ref extended,ref budget,HistoryLimit-result.Sessions.Count,unique);
                            if (data.Id==null) continue;
                            if (stream.Length!=data.Size || File.GetLastWriteTimeUtc(f.FullName)!=data.Written) {
                                result.HistoryPartial=true; continue;
                            }
                        }
                        if (data.Id!="") unique.Add(data.Id);
                        var entry=Item(f,data,since.LocalDateTime);
                        if (entry.Result!=null && entry.Result.Bytes>ResultLocation.MaxBytes) entry.Result=null;
                        result.Sessions.Add(entry);
                    }
                    catch (IOException) { result.HistoryPartial=true; }
                    catch (UnauthorizedAccessException) { result.HistoryPartial=true; }
                    catch (ArgumentException) { result.HistoryPartial=true; }
                    catch (InvalidOperationException) { result.HistoryPartial=true; }
                }
            }
            catch (Exception) { result.HistoryPartial=true; }
            return result;
        }

        static FileInfo[] LiveFiles(string root,DateTimeOffset now)
        {
            var next=new Dictionary<string,Observation>();
            var cutoff=now.UtcDateTime.AddHours(-1);
            var files=new List<KeyValuePair<FileInfo,DateTime>>();
            foreach(var f in Enumerable.Range(0,7)
                .Select(i=>new DirectoryInfo(Path.Combine(root,now.AddDays(-i).ToString("yyyy/MM/dd",CultureInfo.InvariantCulture))))
                .Where(d=>d.Exists).SelectMany(d=>d.EnumerateFiles("rollout-*.jsonl"))) {
                var written=f.LastWriteTimeUtc;
                if (written>now.UtcDateTime || (f.Attributes&FileAttributes.ReparsePoint)!=0) continue;
                var updated=written;
                if (next.Count<CandidateLimit) {
                    Observation last;
                    var current=new Observation {Length=f.Length,Written=written};
                    if (observed.TryGetValue(f.FullName,out last) && written==last.Written && f.Length>=last.Length) {
                        current.Grew=f.Length>last.Length ? now.UtcDateTime : last.Grew;
                        if (current.Grew>updated) updated=current.Grew;
                    }
                    next[f.FullName]=current;
                }
                if (updated>=cutoff) files.Add(new KeyValuePair<FileInfo,DateTime>(f,updated));
            }
            observed=next;
            return files.OrderByDescending(pair=>pair.Value).Take(65).Select(pair=>pair.Key).ToArray();
        }

        public static MeterInfo Read()
        {
            var result = new MeterInfo();
            try
            {
                var root=Path.Combine(Home(),"sessions");
                if (!Directory.Exists(root)) return result;
                var now=DateTimeOffset.Now;
                // shortcut: scan seven start dates; older resumed threads need a session index.
                var files=LiveFiles(root,now);
                byte[] buffer=null,extended=null;
                int budget=8*1024*1024;
                var unique=new HashSet<string>();
                var json=new JavaScriptSerializer { MaxJsonLength=8192 };
                var next=new Dictionary<string,Snapshot>();
                bool complete=files.Length<=64;
                Snapshot latest=null;
                foreach (var f in files.Take(64))
                {
                    try
                    {
                        Snapshot data;
                        if (!cache.TryGetValue(f.FullName,out data) || data.Size!=f.Length || data.Written!=f.LastWriteTimeUtc || (data.Shallow && budget>0)) {
                            data=new Snapshot { Size=f.Length,Written=f.LastWriteTimeUtc };
                            if (buffer==null) buffer=new byte[Page];
                            using (var stream=f.Open(FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                                Parse(stream,buffer,json,now,data,ref extended,ref budget);
                        }
                        next[f.FullName]=data;
                        if (data.Id==null) continue;
                        if (data.Id!="" && !unique.Add(data.Id)) continue;
                        if (data.Sample>=now.LocalDateTime.AddHours(-1) && (latest==null || data.Sample>latest.Sample)) latest=data;
                        var entry=Item(f,data,now.LocalDateTime.AddHours(-1));
                        DateTime? done=entry.Completed;
                        if (data.State=="本轮结束" && done>now.LocalDateTime.AddMinutes(-5) && (!result.LastCompletion.HasValue || done>result.LastCompletion))
                            result.LastCompletion=done;
                        result.Sessions.Add(entry);
                    }
                    catch (IOException) { complete=false; }
                    catch (UnauthorizedAccessException) { complete=false; }
                    catch (ArgumentException) { complete=false; }
                    catch (InvalidOperationException) { complete=false; }
                }
                cache=next;
                if (complete) result.RecentSessions=result.Sessions.Count(s=>s.Updated>=now.LocalDateTime.AddMinutes(-10));
                if (latest==null) return result;
                // A newer account snapshot supersedes both periods, including missing ones.
                foreach (var p in new[] { latest.Quota.primary, latest.Quota.secondary })
                {
                    if (p==null || !(p.used_percent>=0 && p.used_percent<=100) ||
                        (p.window_minutes!=300 && p.window_minutes!=10080) ||
                        !(p.resets_at>now.ToUnixTimeSeconds() && p.resets_at<=now.AddMinutes(p.window_minutes+1).ToUnixTimeSeconds())) continue;
                    var reset=DateTimeOffset.FromUnixTimeSeconds(p.resets_at.Value).LocalDateTime;
                    if (p.window_minutes==300) { result.FiveLeft=100-p.used_percent; result.FiveReset=reset; }
                    else { result.WeekLeft=100-p.used_percent; result.WeekReset=reset; }
                    result.SampleTime=latest.Sample;
                }
                return result;
            }
            catch (Exception) { return new MeterInfo(); }
        }
    }
}
