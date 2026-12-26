using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Orbit
{
    internal sealed class Snippet { public string Id, Title, Text; }

    internal sealed class SnippetStore : ProtectedStore<List<Snippet>>
    {
        public SnippetStore(string file) : base(file,"Orbit.Snippets.v1","常用语") {}

        protected override void Validate(List<Snippet> rows)
        {
            if (rows==null || rows.Count>60) throw new InvalidOperationException("最多可保存 60 条常用语");
            var ids=new HashSet<Guid>();
            foreach (var row in rows) {
                Guid id;
                if (row==null || row.Id==null || row.Id.Length!=36 || !Guid.TryParseExact(row.Id,"D",out id) || id==Guid.Empty || !ids.Add(id))
                    throw new InvalidOperationException("常用语编号无效或重复");
                if (String.IsNullOrWhiteSpace(row.Title) || row.Title.Length>48)
                    throw new InvalidOperationException("标题需要 1 至 48 个字符");
                if (String.IsNullOrWhiteSpace(row.Text) || row.Text.Length>16000)
                    throw new InvalidOperationException("正文需要 1 至 16000 个字符");
            }
        }

        protected override List<Snippet> Decode(BinaryReader input)
        {
            var rows=new List<Snippet>();
            int count=input.ReadByte();
            if (count>60) throw new InvalidDataException();
            for (int i=0;i<count;i++) rows.Add(new Snippet {
                Id=input.ReadString(),Title=input.ReadString(),Text=input.ReadString()
            });
            return rows;
        }

        protected override void Encode(BinaryWriter output,List<Snippet> rows)
        {
            output.Write((byte)rows.Count);
            foreach (var row in rows) { output.Write(row.Id); output.Write(row.Title); output.Write(row.Text); }
        }
    }

    // Each file format has its own DPAPI entropy. The snippet payload stays byte-compatible with v1.
    internal abstract class ProtectedStore<T> where T : new()
    {
        readonly byte[] purpose;
        static readonly Encoding Utf8=new UTF8Encoding(false,true);
        readonly string file,label;
        byte[] snapshot;
        bool loaded;

        protected ProtectedStore(string file,string purpose,string label)
        {
            this.purpose=Encoding.ASCII.GetBytes(purpose);
            this.label=label;
            try {
                this.file=Path.GetFullPath(file);
                if (this.file.StartsWith(@"\\") || this.file.IndexOf(':',2)>=0 || Path.GetFileName(this.file).Length==0)
                    throw new ArgumentException();
            } catch (Exception) { throw new InvalidOperationException("请使用有效的本地文件路径"); }
        }

        protected abstract void Validate(T data);
        protected abstract T Decode(BinaryReader input);
        protected abstract void Encode(BinaryWriter output,T data);

        FileStream OpenCurrent()
        {
            try { return new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        static byte[] ReadBytes(FileStream stream)
        {
            if (stream.Length==0 || stream.Length>4*1024*1024) throw new InvalidDataException();
            using (var reader=new BinaryReader(stream,Utf8,true)) return reader.ReadBytes((int)stream.Length);
        }

        public T Load()
        {
            loaded=false;
            T data;
            try {
                using (var current=OpenCurrent()) snapshot=current==null ? null : ReadBytes(current);
                if (snapshot==null) data=new T();
                else {
                    var plain=ProtectedData.Unprotect(snapshot,purpose,DataProtectionScope.CurrentUser);
                    using (var input=new BinaryReader(new MemoryStream(plain),Utf8)) {
                        data=Decode(input);
                        if (input.BaseStream.Position!=input.BaseStream.Length) throw new InvalidDataException();
                    }
                    Validate(data);
                }
                loaded=true;
                return data;
            } catch (Exception) { throw new InvalidOperationException("无法读取或解密"+label+"，已保留原文件"); }
        }

        public void Save(T data)
        {
            byte[] baseline=snapshot;
            if (!loaded) throw new InvalidOperationException("请先重新加载"+label);
            Validate(data);
            string temp=null;
            try {
                byte[] encrypted;
                using (var buffer=new MemoryStream()) {
                    using (var output=new BinaryWriter(buffer,Utf8,true)) Encode(output,data);
                    encrypted=ProtectedData.Protect(buffer.ToArray(),purpose,DataProtectionScope.CurrentUser);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                string next=file+"."+Guid.NewGuid().ToString("N")+".tmp";
                using (var output=new FileStream(next,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    temp=next;
                    output.Write(encrypted,0,encrypted.Length);
                    output.Flush(true);
                }
                // Serialize the compare-and-replace even when two instances create the first file.
                using (new FileStream(file+".lock",FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose))
                using (var current=OpenCurrent()) {
                    if ((current==null)!=(baseline==null) || (current!=null && !baseline.SequenceEqual(ReadBytes(current)))) {
                        loaded=false;
                        throw new InvalidOperationException(label+"已被其他程序修改，请重新加载后再保存");
                    }
                    if (current==null) File.Move(next,file);
                    else File.Replace(next,file,null);
                    temp=null;
                    snapshot=encrypted;
                }
            } catch (InvalidOperationException) { throw; }
            catch (Exception) { throw new InvalidOperationException("无法保存"+label+"，请检查文件是否被占用或无写入权限"); }
            finally { if (temp!=null) try { File.Delete(temp); } catch (IOException) {} catch (UnauthorizedAccessException) {} }
        }
    }
}
