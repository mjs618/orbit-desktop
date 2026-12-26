using System;
using System.IO;
using System.Linq;
using System.Text;
using Orbit;

class Check
{
    static readonly string Id=Guid.NewGuid().ToString("D");
    static readonly string Stamp=DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O");
    static readonly string Header="{\"type\":\"session_meta\",\"payload\":{\"id\":\""+Id+"\",\"source\":\"vscode\"}}\n";
    static readonly string Home=Path.Combine(Environment.CurrentDirectory,"reader-fixture-"+Guid.NewGuid().ToString("N"));
    static string file;
    static int count;
    static void Assert(bool cond,[System.Runtime.CompilerServices.CallerLineNumber] int line=0) {
        if (!cond) throw new Exception("assertion failed at "+line);
        count++;
    }
    static string Record(string body,string kind="task_complete") {
        return "{\"timestamp\":\""+Stamp+"\",\"ordinal\":3,\"type\":\"event_msg\",\"payload\":{\"type\":\""+kind+"\",\"turn_id\":\"sample\",\"last_agent_message\":"+body+",\"duration_ms\":1550}}";
    }
    static SessionItem Fixture(string text) {
        // Clear Meter's in-memory metadata without ever consulting a real profile.
        if(File.Exists(file)) File.Delete(file);
        Meter.Read();
        File.WriteAllText(file,text);
        return Meter.Read().Sessions.Single();
    }
    static void Reject(SessionItem s,[System.Runtime.CompilerServices.CallerLineNumber] int line=0) {
        try { ResultReader.Read(s); }
        catch(InvalidOperationException e) {
            Assert(e.Message.Length<40 && !e.Message.Contains(Id) && !e.Message.Contains("sample") &&
                !e.Message.Contains(Home) && !e.Message.Contains("fixture"),line);
            return;
        }
        throw new Exception("expected rejection at "+line);
    }
    static void Main() {
        Environment.SetEnvironmentVariable("CODEX_HOME",Home);
        var dir=Path.Combine(Home,"sessions",DateTime.Now.ToString("yyyy/MM/dd"));
        Directory.CreateDirectory(dir);
        file=Path.Combine(dir,"rollout-check-"+Id+".jsonl");
        const string plain="\"测验 🚀\\n\\u6d4b\\t\\\"引用\\\" \\\\code <b>text</b>\"";
        const string result="测验 🚀\n测\t\"引用\" \\code <b>text</b>";
        string latest=Record(plain);
        string first=Record("\"first\"").Replace(Stamp,DateTimeOffset.UtcNow.AddMinutes(-4).ToString("O"));
        string big=Record("\""+new string('x',370000)+"\"","agent_message");
        string history=Header+first+"\n"+big+"\n"+latest+"\r\n"+big+"\n";
        var session=Fixture(history);
        Assert(ResultReader.Read(session)==result);
        Assert(ResultReader.Read(Meter.Read().Sessions.Single())==result);
        string actualHeader=Header.Replace("{\"type\"","{\"timestamp\":\""+Stamp+"\",\"ordinal\":0,\"type\"")
            .Replace("\"vscode\"","\"cli\",\"model_provider\":\"example\",\"base_instructions\":{\"text\":\""+new string('i',4000)+"\"}");
        var utc=DateTime.UtcNow.AddSeconds(-3).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");
        Assert(ResultReader.Read(Fixture(actualHeader+latest.Replace(Stamp,utc)))==result);
        var roots=actualHeader.Replace("\"source\":\"cli\"","\"cwd\":\"D:\\\\sample\",\"runtime_workspace_roots\":[\"D:\\\\sample\",\"E:\\\\工作\\\\项目\"],"+
            "\"originator\":\"desktop\",\"cli_version\":\"0.1\",\"source\":\"vscode\",\"thread_source\":\"local\"");
        Assert(ResultReader.Read(Fixture(roots+latest.Replace(Stamp,utc)))==result);
        Assert(Meter.HeaderLength(Encoding.UTF8.GetBytes(roots),Encoding.UTF8.GetByteCount(roots))==
            Encoding.UTF8.GetByteCount(roots.Substring(0,roots.IndexOf(",\"base_instructions\":",StringComparison.Ordinal))));
        Reject(Fixture(Header.Replace("\"source\":\"vscode\"","\"runtime_workspace_roots\":[{\"source\":\"vscode\"}]")+latest));
        Assert(ResultReader.Read(Fixture(Header+latest+"\n"))==result);
        Assert(ResultReader.Read(Fixture(Header+Record("\"same stamp\"")+"\n"+latest))==result);
        Assert(ResultReader.Read(Fixture(Header+Record("\"\\/Date(0)\\/\"")))=="/Date(0)/");
        Reject(Fixture(Header+latest.Replace(Stamp,DateTime.Now.AddMinutes(-1).ToString("yyyy-MM-dd'T'HH:mm:ss"))));
        Assert(ResultReader.Read(Fixture(Header+big+big+big+big+big+big+"\n"+latest))==result);
        Reject(null);
        Reject(Fixture(Header+first+"\n"+Record("null")));
        Reject(Fixture(Header+first+"\n"+latest.Replace("last_agent_message","message")));
        Reject(Fixture(Header+first+"\n"+latest+"\n"+Record("\"later\"","task_started")));
        Reject(Fixture(Header+latest+"\n"+Record("\"later\"","turn_aborted")));
        Reject(Fixture(Header+Record("true")));
        Reject(Fixture(Header+Record("\"\\u0000\"")));
        Reject(Fixture(Header+Record("\"\\t\\n  \"")));
        Reject(Fixture(Header+Record("{\"last_agent_message\":\"other\"}")));
        Reject(Fixture(Header+Record("\"x\",\"last_agent_message\":\"other\"")));
        Reject(Fixture(Header+Record("\"x\",\"type\":\"other\"")));
        Reject(Fixture(Header+Record("\""+new string('a',65537)+"\"")));
        Reject(Fixture(Header+Record("\""+new string('a',300000)+"\"")));
        Assert(ResultReader.Read(Fixture(Header+Record("\""+new string('a',65536)+"\""))).Length==65536);
        Reject(Fixture(Header.Replace(Id,Guid.Empty.ToString("D"))+latest));
        Reject(Fixture(Header.Replace(Id,Guid.NewGuid().ToString("D"))+latest));
        Reject(Fixture(Header.Replace("\"source\":\"vscode\"","\"fake\":{\"source\":\"vscode\"}")+latest));
        Reject(Fixture(Header.Replace("\"source\":\"vscode\"","\"source\":\"vscode\",\"source\":\"exec\"")+latest));
        session=Fixture(Header+latest);
        session.Completed=session.Completed.Value.AddSeconds(-2); session.ActivityTime=session.Completed;
        Reject(session);
        session=Fixture(Header+latest);
        session.Id="invalid";
        Reject(session);
        session=Fixture(Header+latest);
        File.AppendAllText(file,"\n"+first);
        Reject(session);
        session=Fixture(Header+latest);
        File.WriteAllText(file,Header+latest.Replace("code","fake"));
        File.SetLastWriteTimeUtc(file,session.Result.Written);
        Reject(session);
        session=Fixture(Header+latest);
        File.WriteAllText(file,Header.Replace("vscode","malice")+latest);
        File.SetLastWriteTimeUtc(file,session.Result.Written);
        Reject(session);
        session=Fixture(Header+latest);
        Environment.SetEnvironmentVariable("CODEX_HOME",Path.Combine(Home,"other"));
        Reject(session);
        Environment.SetEnvironmentVariable("CODEX_HOME",Home);
        File.Delete(file);
        Reject(session);
        Console.WriteLine("reader synthetic checks={0} passed",count);
    }
}
