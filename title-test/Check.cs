using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using Orbit;

class Check
{
    const string A="af8d1693-5e16-4aa3-8c35-dc8f713a0001", B="af8d1693-5e16-4aa3-8c35-dc8f713a0002";
    static string Row(string id,string title) {
        return "{\"id\":\""+id+"\",\"thread_name\":\""+title+"\"}";
    }
    static void Verify(bool condition,string label) {
        if (!condition) throw new Exception(label);
        Console.WriteLine("ok "+label);
    }
    static void Main() {
        var home=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"title-fixture-"+Guid.NewGuid().ToString("N"));
        var file=Path.Combine(home,"session_index.jsonl");
        var plain=new UTF8Encoding(false);
        Directory.CreateDirectory(home);
        try {
            Verify(TitleIndex.Read(null).Count==0 && TitleIndex.Read("\0").Count==0 && TitleIndex.Read(home).Count==0 &&
                !File.Exists(file),"missing or invalid home");
            File.WriteAllText(file,Row(A,"旧名")+"\r\n"+Row(B,"测试\\\"标题\\\" 🚀")+"\r"+
                Row(A.ToUpperInvariant()," \\n新\\t名\\u202e\\u200b\\u007f\U000E0001 ")+"\n"+
                Row(A,"\\r\\n\\t\\u200b ")+"\n"+Row(B,"未写完").TrimEnd('}'),Encoding.UTF8);
            var names=TitleIndex.Read(home);
            Verify(names.Count==2 && names[A]=="新名" && names[B.ToUpperInvariant()]=="测试\"标题\" 🚀",
                "BOM, CR/LF, last valid name, case insensitive keys, controls and format");
            File.WriteAllText(file,Row(A,new string('a',115)+"😀尾")+"\n"+Row(B,new string('b',114)+"😀尾"),plain);
            names=TitleIndex.Read(home);
            Verify(names[A]==new string('a',115) && names[B]==new string('b',114)+"😀","safe UTF-16 limit, final line without newline");
            File.WriteAllText(file,Row(A,"保留")+"\n"+Row("bad","invalid")+"\n"+Row(Guid.Empty.ToString(),"empty")+"\n"+
                Row(B.Replace("-",""),"wrong format")+"\n"+Row(A,"invalid\\q")+"\n"+Row(" "+A,"invalid space")+"\n"+
                "{\"id\":\""+A+"\",\"thread_name\":true}\n"+Row(A,"\\n\\r")+"\n",plain);
            using (var stream=new FileStream(file,FileMode.Append,FileAccess.Write,FileShare.ReadWrite)) {
                var invalid=plain.GetBytes(Row(A,"INVALID")+"\n"+Row(B,"后续有效"));
                invalid[Array.IndexOf(invalid,(byte)'I')]=0xff;
                stream.Write(invalid,0,invalid.Length);
                stream.Flush();
                names=TitleIndex.Read(home);
                Verify(names.Count==2 && names[A]=="保留" && names[B]=="后续有效","shared writer, invalid GUID, malformed JSON and UTF-8 isolated");
            }
            using (var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.None))
                Verify(TitleIndex.Read(home).Count==0,"exclusive lock");
            // Clip a multibyte character and ensure an old title outside the tail stays out.
            int limit=4*1024*1024;
            var tail="\n"+Row(B,"早于最后 512 KiB")+"\n";
            var old=Row(A,"越界")+"\n";
            File.WriteAllText(file,old+"汉"+tail+new string('x',limit-2-plain.GetByteCount(tail)),plain);
            names=TitleIndex.Read(home);
            Verify(names.Count==1 && names[B]=="早于最后 512 KiB","4 MiB byte window with clipped UTF-8");
            var candidate=Row(A,"截断前有其他内容")+"\n"+Row(B,"合法")+"\n";
            var exact=candidate+new string('x',limit-plain.GetByteCount(candidate));
            File.WriteAllText(file,exact,plain);
            Verify(TitleIndex.Read(home).Count==2,"exactly 4 MiB keeps the first complete row");
            File.WriteAllText(file,"junk"+exact,plain);
            names=TitleIndex.Read(home);
            Verify(names.Count==1 && names[B]=="合法","never interpret a clipped suffix as a complete row");
            using (var writer=new StreamWriter(file,false,plain)) {
                for (int i=0;i<30000;i++) writer.WriteLine(Row("af8d1693-5e16-4aa3-8c35-"+i.ToString("D12"),"合成会话 "+i));
                writer.WriteLine(Row("af8d1693-5e16-4aa3-8c35-000000029999","更新"));
            }
            var timer=Stopwatch.StartNew();
            names=TitleIndex.Read(home);
            timer.Stop();
            Verify(names.Count==30000 && names["af8d1693-5e16-4aa3-8c35-000000029999"]=="更新",
                "30001 synthetic records, "+timer.ElapsedMilliseconds+" ms");
        } finally {
            File.Delete(file);
            Directory.Delete(home);
        }
    }
}
