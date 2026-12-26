using System;
using System.Diagnostics;
using System.Linq;
using System.Reflection;

// Configure only the assembly running inside this test process, before opening a window.
static class TestProfile
{
    internal static bool Isolate(Assembly app,string home,params Process[] fixtures)
    {
        Environment.SetEnvironmentVariable("CODEX_HOME",home);
        if (app.GetName().Version < new Version(0,6)) {
            Console.WriteLine("Legacy comparison: client activity and desktop window enumeration are not isolated. Snapshots disabled.");
            return false;
        }
        const BindingFlags flags=BindingFlags.Static|BindingFlags.NonPublic;
        var allowed=fixtures.Select(p=>(uint)p.Id).ToArray();
        app.GetType("Orbit.ClientActivity",true).GetField("Profile",flags).SetValue(null,home);
        app.GetType("Orbit.WindowList",true).GetField("IncludeProcess",flags).SetValue(null,(Func<uint,bool>)(pid=>allowed.Contains(pid)));
        return true;
    }
}
