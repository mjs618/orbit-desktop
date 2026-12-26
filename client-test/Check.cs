using System;
using System.Diagnostics;
using System.IO;
using Orbit;

class Check
{
    static readonly DateTime Now=new DateTime(2026,12,26,10,0,0,DateTimeKind.Utc);
    static void Example(string folder,string name,int minutes,bool empty=false)
    {
        var path=Path.Combine(folder,name);
        Directory.CreateDirectory(folder);
        File.WriteAllText(path,empty ? "" : "{}");
        File.SetLastWriteTimeUtc(path,Now.AddMinutes(minutes));
    }
    static void Main()
    {
        string home=Path.GetFullPath("fixture-"+Guid.NewGuid().ToString("N"));
        if (ClientActivity.Read(home,Now).Count!=0) throw new Exception("missing root");
        string c=Path.Combine(home,".claude","projects","one");
        Example(c,Guid.NewGuid()+".jsonl",-60);
        Example(c,Guid.NewGuid()+".jsonl",-61);
        Example(c,Guid.NewGuid()+".jsonl",1);
        Example(c,Guid.NewGuid()+".jsonl",0,true);
        Example(c,"agent.jsonl",-1);
        Example(Path.Combine(c,"subagents"),Guid.NewGuid()+".jsonl",-1);
        string g=Path.Combine(home,".gemini","tmp","two","chats");
        Example(g,"session-2026-12-26T09-00-a9b26d1e.jsonl",-1);
        Example(g,"session-2026-12-26T09-01-2a3565e4.jsonl",0);
        Example(g,"session-partial.jsonl",-1);
        Example(g,"session-2026-12-26T08-01-2abc5533.jsonl",-120);
        var watch=Stopwatch.StartNew();
        var data=ClientActivity.Read(home,Now);
        if(data.Count!=2 || !data["Claude"].Contains(" 1 份") || !data["Gemini"].Contains(" 2 份")) throw new Exception("count");
        var elapsed=watch.ElapsedMilliseconds;
        watch.Restart();
        for(int i=0;i<10;i++) ClientActivity.Read(home,Now);
        Console.WriteLine("synthetic client elapsed_ms={0} warm_average_ms={1:F2}",elapsed,watch.Elapsed.TotalMilliseconds/10);
        if(ClientActivity.Read(home,Now.AddHours(2)).Count!=0) throw new Exception("stale");
        Console.WriteLine("ClientActivity checks passed");
    }
}
