using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Orbit;

class Check
{
    static void Assert(bool ok,string name) { if (!ok) throw new Exception(name); }
    static void Refused(Action act) {
        try { act(); }
        catch (InvalidOperationException ex) {
            Assert(ex.Message.Any(c=>c>=0x4e00 && c<=0x9fff),"localized error");
            return;
        }
        throw new Exception("unexpected acceptance");
    }

    static string Id() { return Guid.NewGuid().ToString("D"); }

    static void Legacy(string path) {
        var purpose=Encoding.ASCII.GetBytes("Orbit.Snippets.v1");
        string id=Id();
        using (var raw=new MemoryStream()) {
            using (var writer=new BinaryWriter(raw,Encoding.UTF8,true)) {
                writer.Write((byte)1); writer.Write(id); writer.Write("旧版"); writer.Write("测试\r\n中文");
            }
            File.WriteAllBytes(path,ProtectedData.Protect(raw.ToArray(),purpose,DataProtectionScope.CurrentUser));
        }
        var old=File.ReadAllBytes(path);
        var other=new SessionStore(path);
        Refused(()=>other.Load());
        Refused(()=>other.Save(new SessionState { SinceUtc=DateTime.UtcNow }));
        Assert(old.SequenceEqual(File.ReadAllBytes(path)),"legacy file preserved");
        var store=new SnippetStore(path);
        var rows=store.Load();
        Assert(rows.Single().Id==id && rows[0].Text=="测试\r\n中文","legacy read");
        rows[0].Title="更新";
        store.Save(rows);
        var plain=ProtectedData.Unprotect(File.ReadAllBytes(path),purpose,DataProtectionScope.CurrentUser);
        using (var reader=new BinaryReader(new MemoryStream(plain))) {
            Assert(reader.ReadByte()==1 && reader.ReadString()==id && reader.ReadString()=="更新"
                && reader.ReadString()=="测试\r\n中文" && reader.BaseStream.Position==plain.Length,"legacy write");
        }
    }

    static void Main() {
        string dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"state-"+Id());
        string path=Path.Combine(dir,"state.dat"),id=Id();
        var store=new SessionStore(path);
        var stale=new SessionStore(path);
        var now=DateTime.UtcNow;
        Refused(()=>store.Save(new SessionState { SinceUtc=now }));
        var s=store.Load();
        stale.Load();
        Assert(s.SinceUtc==default(DateTime) && s.ReadUtc.Count+s.RemindUtc.Count+s.Stars.Count==0
            && !Directory.Exists(dir),"load empty without writes");
        Refused(()=>store.Save(s));
        s.SinceUtc=now.AddHours(-4);
        s.ReadUtc.Add(id,now);
        s.RemindUtc.Add(id,now.AddHours(1));
        s.Stars.Add(id,"中文 ⭐ state-sample-307");
        store.Save(s);
        Refused(()=>stale.Save(s));
        Refused(()=>new SnippetStore(path).Load());
        byte[] first=File.ReadAllBytes(path);
        Assert(!Encoding.UTF8.GetString(first).Contains("state-sample-307"),"plaintext title");
        var restart=new SessionStore(path).Load();
        Assert(restart.SinceUtc==s.SinceUtc && restart.SinceUtc.Kind==DateTimeKind.Utc
            && restart.ReadUtc[id]==now && restart.ReadUtc[id].Kind==DateTimeKind.Utc
            && restart.RemindUtc[id]==s.RemindUtc[id] && restart.RemindUtc[id].Kind==DateTimeKind.Utc
            && restart.Stars[id.ToUpperInvariant()]==s.Stars[id],"restart");
        stale.Load();
        s.Stars.Clear(); s.RemindUtc.Clear();
        store.Save(s);
        Refused(()=>stale.Save(restart));
        var removed=stale.Load();
        Assert(removed.Stars.Count==0 && removed.RemindUtc.Count==0 && removed.ReadUtc[id]==now,"remove");

        s.ReadUtc[id]=now.ToLocalTime(); Refused(()=>store.Save(s));
        s.ReadUtc[id]=now;
        s.RemindUtc["oops"]=now; Refused(()=>store.Save(s));
        s.RemindUtc.Clear();
        s.Stars[id]=" "; Refused(()=>store.Save(s));
        s.Stars[id]=new string('字',161); Refused(()=>store.Save(s));
        s.Stars.Clear();
        for (int i=0;i<2048;i++) {
            string key=i==0?id:Id();
            s.ReadUtc[key]=now;
            if (i<100) { s.Stars[key]=new string('字',160); s.RemindUtc[key]=now; }
        }
        store.Save(s);
        var full=stale.Load();
        Assert(full.ReadUtc.Count==2048 && full.Stars.Count==100 && full.RemindUtc.Count==100,"limits");
        string extra=Id();
        s.ReadUtc.Add(extra,now); Refused(()=>store.Save(s)); s.ReadUtc.Remove(extra);
        s.Stars.Add(extra,"新"); Refused(()=>store.Save(s)); s.Stars.Remove(extra);
        s.RemindUtc.Add(extra,now); Refused(()=>store.Save(s)); s.RemindUtc.Remove(extra);
        int ok=0;
        Parallel.ForEach(new[]{store,stale},writer=>{
            try { writer.Save(restart); Interlocked.Increment(ref ok); }
            catch(InvalidOperationException) {}
        });
        Assert(ok==1 && store.Load().Stars.Count==1,"one writer");
        File.WriteAllBytes(path,first);
        Refused(()=>store.Save(s));
        Assert(first.SequenceEqual(File.ReadAllBytes(path)),"external edit preserved");
        store.Load();
        first[first.Length-1]^=1;
        File.WriteAllBytes(path,first);
        Refused(()=>store.Load()); Refused(()=>store.Save(s));
        Assert(first.SequenceEqual(File.ReadAllBytes(path)) && Directory.GetFiles(dir).Length==1,"corruption preserved");
        string legacy=Path.Combine(dir,"old.dat");
        Legacy(legacy);
        File.Delete(legacy); File.Delete(path); Directory.Delete(dir);
        Console.WriteLine("Session checks passed (restart, limits, conflict, corruption, separation, v1 compatibility)");
    }
}
