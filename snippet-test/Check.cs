using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Orbit;

class Check
{
    static void Assert(bool ok,string check) { if (!ok) throw new Exception(check); }
    static void Refused(Action operation) {
        try { operation(); } catch (InvalidOperationException error) {
            Assert(error.Message.Any(c=>c>=0x4e00 && c<=0x9fff),"localized error");
            return;
        }
        throw new Exception("operation unexpectedly accepted");
    }
    static Snippet Row(string text) {
        return new Snippet { Id=Guid.NewGuid().ToString("D"),Title="常用回复",Text=text };
    }
    static void Main() {
        var dir=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"sample-"+Guid.NewGuid().ToString("N"));
        var path=Path.Combine(dir,"saved.dat");
        var first=new SnippetStore(path);
        Assert(first.Load().Count==0 && !Directory.Exists(dir),"no writes during load");
        var stale=new SnippetStore(path);
        stale.Load();
        const string body="测试内容\r\n换行 🐳 example-unique-31873";
        var rows=new List<Snippet>{Row(body)};
        first.Save(rows);
        var ciphertext=File.ReadAllBytes(path);
        Assert(!Encoding.UTF8.GetString(ciphertext).Contains("example-unique-31873"),"plaintext");
        Refused(()=>stale.Save(rows));
        Assert(new SnippetStore(path).Load().Single().Text==body,"restart");
        var second=stale.Load();
        rows[0].Text="编辑后的内容";
        first.Save(rows);
        Refused(()=>stale.Save(second));
        Assert(stale.Load().Single().Text==rows[0].Text,"stale edit");
        Refused(()=>first.Save(new List<Snippet>{rows[0],rows[0]}));
        Refused(()=>first.Save(new List<Snippet>{Row(" ")}));
        Refused(()=>first.Save(new List<Snippet>{Row(new string('字',16001))}));
        var bad=Row("x");bad.Title=new string('字',49);
        Refused(()=>first.Save(new List<Snippet>{bad}));
        bad.Title="x";bad.Id="wrong";
        Refused(()=>first.Save(new List<Snippet>{bad}));
        var full=Enumerable.Range(0,60).Select(i=>Row(new string('字',16000))).ToList();
        full[0].Title=new string('字',48);
        first.Save(full);
        Assert(stale.Load().Count==60,"maximum");
        full.Add(Row("extra"));
        Refused(()=>first.Save(full));
        first.Save(new List<Snippet>());
        Assert(first.Load().Count==0,"remove all");
        stale.Load();
        int successes=0;
        Parallel.ForEach(new[]{first,stale},store=>{
            try { store.Save(rows); System.Threading.Interlocked.Increment(ref successes); }
            catch(InvalidOperationException) {}
        });
        Assert(successes==1 && first.Load().Single().Text==rows[0].Text,"only one writer");
        var saved=File.ReadAllBytes(path);
        using (File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None))
            Refused(()=>first.Save(rows));
        Assert(File.ReadAllBytes(path).SequenceEqual(saved),"locked file unchanged");
        File.Move(path,path+".moved");
        Refused(()=>first.Save(rows));
        Assert(!File.Exists(path),"no accidental recreation");
        File.Move(path+".moved",path);
        first.Load();
        File.WriteAllBytes(path,ciphertext);
        Refused(()=>first.Save(rows));
        Assert(File.ReadAllBytes(path).SequenceEqual(ciphertext),"external edit preserved");
        first.Load();
        ciphertext[ciphertext.Length-1]^=1;
        File.WriteAllBytes(path,ciphertext);
        Refused(()=>first.Save(rows));
        Refused(()=>first.Load());
        Refused(()=>first.Save(rows));
        Assert(File.ReadAllBytes(path).SequenceEqual(ciphertext) && Directory.GetFiles(dir).Length==1,"corruption preserved and no temp files");
        Console.WriteLine("Snippet store checks passed");
    }
}
