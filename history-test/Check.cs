using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Orbit;

class HistoryCheck
{
    static readonly DateTimeOffset Now=DateTimeOffset.Now;
    static readonly string Root=Path.GetFullPath("history-fixture-"+Guid.NewGuid().ToString("N"));
    static readonly List<string> Created=new List<string>();
    static int checks;
    static void Assert(bool ok,[System.Runtime.CompilerServices.CallerLineNumber] int line=0) {
        if (!ok) throw new Exception("assertion failed at "+line);
        checks++;
    }
    static string Event(DateTimeOffset t,string kind,string fields="") {
        return "{\"timestamp\":\""+t.UtcDateTime.ToString("O")+"\",\"ordinal\":5,\"type\":\"event_msg\",\"payload\":{\"type\":\""+kind+"\""+fields+"}}\n";
    }
    static string End(DateTimeOffset time,string message) {
        return Event(time,"task_complete",",\"last_agent_message\":\""+message+"\"");
    }
    static string Write(string key,string id,int day,DateTimeOffset updated,string events,string source="\"vscode\"") {
        string dir=Path.Combine(Environment.GetEnvironmentVariable("CODEX_HOME"),"sessions",Now.AddDays(-day).ToString("yyyy/MM/dd"));
        Directory.CreateDirectory(dir);
        string file=Path.Combine(dir,"rollout-"+key+".jsonl");
        File.WriteAllText(file,"{\"type\":\"session_meta\",\"payload\":{\"id\":\""+id+"\",\"cwd\":\"D:\\\\demo\\\\历史项目\",\"source\":"+source+"}}\n"+events);
        Created.Add(file);
        File.SetLastWriteTimeUtc(file,updated.UtcDateTime);
        return file;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct Io { public ulong Reads,Writes,Other,Bytes,Written,Extra; }
    [DllImport("kernel32.dll")] static extern bool GetProcessIoCounters(IntPtr process,out Io counters);
    static ulong Bytes() {
        using(var process=Process.GetCurrentProcess()) {
            Io io;
            if (!GetProcessIoCounters(process.Handle,out io)) throw new Exception("I/O measurement failed");
            return io.Bytes;
        }
    }
    static void Main() {
        Environment.SetEnvironmentVariable("CODEX_HOME",Root);
        var noData=Meter.History();
        Assert(noData.HistoryPartial && !noData.Sessions.Any());
        string yesterday=Guid.NewGuid().ToString("D"),live=Guid.NewGuid().ToString("D");
        string open=Guid.NewGuid().ToString("D"),aborted=Guid.NewGuid().ToString("D");
        var ended=new DateTimeOffset(Now.Date.AddDays(-1).AddMinutes(8));
        var started=ended.AddMinutes(-23);
        Write("previous",yesterday,2,ended,Event(started,"task_started")+End(ended,"昨天的结果")+
            Event(ended,"agent_message",",\"data\":\""+new string('x',370000)+"\""),"\"cli\"");
        Write("duplicate",yesterday.ToUpperInvariant(),2,started,End(started,"重复记录"));
        Write("open",open,2,ended.AddMinutes(4),End(ended,"上一轮")+Event(ended.AddMinutes(4),"task_started"));
        Write("aborted",aborted,2,ended.AddMinutes(3),End(ended,"上一轮")+Event(ended.AddMinutes(3),"turn_aborted"));
        Write("invalid","bad",1,ended.AddMinutes(2),End(ended,"缺少编号"));
        Write("aged",Guid.NewGuid().ToString(),6,Now.AddDays(-6),End(Now.AddDays(-8),"过期"));
        Write("outside",Guid.NewGuid().ToString(),7,Now.AddMinutes(-3),End(ended,"目录过期"));
        Write("stale",Guid.NewGuid().ToString(),5,Now.AddDays(-8),End(ended,"文件过期"));
        Write("future",Guid.NewGuid().ToString(),0,Now.AddMinutes(5),End(ended,"未来时间"));
        var recent=Now.AddMinutes(-1);
        var sample=Event(recent,"token_count",",\"rate_limits\":{\"limit_id\":\"codex\",\"primary\":{\"window_minutes\":300,\"used_percent\":25,\"resets_at\":"+Now.AddHours(1).ToUnixTimeSeconds()+"}}");
        Write("live",live,0,recent,End(recent,"今天的结果")+sample);
        for(int i=0;i<106;i++) Write("tool-"+i,Guid.NewGuid().ToString(),1,Now.AddHours(-2),"","{\"subagent\":{}}");
        var current=Meter.Read();
        Assert(current.Sessions.Single().Id==live && current.FiveLeft==75 && current.LastCompletion==recent.LocalDateTime);
        var timer=Stopwatch.StartNew();
        var history=Meter.History();
        Console.WriteLine("small history elapsed_ms={0}",timer.ElapsedMilliseconds);
        Assert(!history.HistoryPartial && history.Sessions.Count==6);
        Assert(!history.LastCompletion.HasValue && !history.SampleTime.HasValue && !history.FiveLeft.HasValue && !history.WeekLeft.HasValue && history.RecentSessions==-1);
        Assert(history.Sessions.Select(s=>s.Updated).SequenceEqual(history.Sessions.Select(s=>s.Updated).OrderByDescending(t=>t)));
        var day=history.Sessions.Single(s=>s.Id==yesterday);
        Assert(day.Project=="历史项目" && day.State=="本轮结束" && day.Completed==ended.LocalDateTime);
        Assert(day.Started==started.LocalDateTime && day.ActivityTime==ended.LocalDateTime && day.Updated==ended.LocalDateTime);
        Assert(ResultReader.Read(day)=="昨天的结果");
        Assert(ResultReader.Read(history.Sessions.First())=="今天的结果");
        Assert(history.Sessions.Single(s=>s.Id=="").Result==null);
        var resumed=history.Sessions.Single(s=>s.Id==open);
        Assert(resumed.State=="近期更新" && resumed.Started==ended.AddMinutes(4).LocalDateTime && resumed.Result==null);
        Assert(history.Sessions.Single(s=>s.Id==aborted).State=="已中断" && history.Sessions.Single(s=>s.Id==aborted).Result==null);
        Assert(!history.Sessions.Last().Completed.HasValue && !history.Sessions.Last().ActivityTime.HasValue);
        var lookup=Task.Run(()=>{ for(int i=0;i<4;i++) if(Meter.History().Sessions.Count!=6) return false; return true; });
        for(int i=0;i<10;i++) {
            var poll=Meter.Read();
            Assert(poll.FiveLeft==75 && poll.LastCompletion==current.LastCompletion &&
                Object.ReferenceEquals(current.Sessions.Single().Result,poll.Sessions.Single().Result));
        }
        Assert(lookup.Result);
        Environment.SetEnvironmentVariable("CODEX_HOME",Path.Combine(Root,"limits"));
        string longId=Guid.NewGuid().ToString(),shortId=Guid.NewGuid().ToString();
        Write("big",longId,1,ended,End(ended,new string('x',300000)));
        Write("short",shortId,1,ended,End(ended,"旧结果")+"{\"timestamp\":\"");
        Write("nested",Guid.NewGuid().ToString(),1,ended,End(ended,"子会话"),"{\"subagent\":{\"source\":\"vscode\"}}");
        Write("touched",yesterday,2,recent,End(ended,"旧结果")+sample);
        var limit=Meter.History();
        Assert(limit.Sessions.Count==3 && !limit.HistoryPartial);
        Assert(limit.Sessions.Single(s=>s.Id==longId).Completed==ended.LocalDateTime && limit.Sessions.Single(s=>s.Id==longId).Result==null);
        Assert(limit.Sessions.Single(s=>s.Id==shortId).Result==null);
        Assert(limit.Sessions.First().Updated==recent.LocalDateTime && limit.Sessions.First().Completed==ended.LocalDateTime);
        Assert(!Meter.Read().Sessions.Single().Completed.HasValue && !Meter.Read().LastCompletion.HasValue);
        Environment.SetEnvironmentVariable("CODEX_HOME",Path.Combine(Root,"large"));
        string payload=Event(ended,"agent_message",",\"data\":\""+new string('x',400*1024)+"\"");
        string oldestKept="";
        for(int i=0;i<110;i++) {
            string id=Guid.NewGuid().ToString();
            if (i==99) oldestKept=id;
            var stamp=ended.AddMinutes(-i);
            Write("large-"+i,id,2,stamp,payload+End(stamp,"样例 "+i));
        }
        ulong before=Bytes();
        timer.Restart();
        var many=Meter.History();
        timer.Stop();
        ulong bytes=Bytes()-before;
        Console.WriteLine("history candidates=110 sessions={0} elapsed_ms={1} process_read_bytes={2}",many.Sessions.Count,timer.ElapsedMilliseconds,bytes);
        Assert(bytes>0 && bytes<=32*1024*1024);
        Assert(many.HistoryPartial && many.Sessions.Count==100 && many.Sessions.Last().Id==oldestKept);
        Assert(ResultReader.Read(many.Sessions.Last())=="样例 99");
        foreach (var path in Created) File.Delete(path);
        Console.WriteLine("history synthetic checks={0} passed",checks);
    }
}
