using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

// Test the actual folded Assistant window, independently of its singleton and saved position.
// A separate process appends synthetic lines so its CPU is not charged to Orbit.
class StreamBench {
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]
    static extern IntPtr WindowStyle(IntPtr handle,int index);
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")]
    static extern IntPtr SetWindowStyle(IntPtr handle,int index,IntPtr value);
    static readonly int[] FinishTicks={14,30,46,62,80,100};
    static double Ms(long a,long b) { return 1000.0*(b-a)/Stopwatch.Frequency; }
    static long Tick() { return Stopwatch.GetTimestamp(); }
    static string Record(string kind,int length=0) {
        return "{\"timestamp\":\""+DateTimeOffset.UtcNow.ToString("O")+"\",\"type\":\"event_msg\",\"payload\":{\"type\":\""+
            kind+"\""+(length>0 ? ",\"data\":\""+new string('x',length)+"\"" : "")+"}}\n";
    }
    static string PathFor(string dir,int i) { return Path.Combine(dir,"rollout-fixture-"+i+".jsonl"); }
    static int WriteEvents() {
        // Writer runs with the per-run fixture directory as its working directory.
        if (!Regex.IsMatch(new DirectoryInfo(".").Name,@"^fixture-[a-f0-9]{32}$")) return 1;
        var dir=Directory.GetDirectories("sessions","*",SearchOption.AllDirectories).Single(d=>File.Exists(PathFor(d,0)));
        int writes=0;
        var start=Tick();
        for(int t=1;t<=100;t++) {
            int delay=(int)(100*t-Ms(start,Tick()));
            if (delay>0) Thread.Sleep(delay);
            for(int i=0;i<FinishTicks.Length;i++) {
                if (t>FinishTicks[i]) continue;
                bool done=t==FinishTicks[i];
                string data=done ? Record("task_complete") : Record("agent_message",1024);
                if (done && (i==0 || i==2)) data+=Record("agent_message",320*1024);
                File.AppendAllText(PathFor(dir,i),data);
                writes++;
                if (done) Console.WriteLine(Tick());
            }
        }
        Console.WriteLine(writes);
        return 0;
    }
    static int Unread(TextBlock text) {
        var match=Regex.Match(text.Text,@"(\d+)\s*条新结果");
        return match.Success ? int.Parse(match.Groups[1].Value) : 0;
    }
    static void Cpu(string phase,long begin,long end,double cpuMs) {
        Console.WriteLine("{0} elapsed_ms={1:F0} process_cpu_ms={2:F1} one_core_pct={3:F2}",
            phase,Ms(begin,end),cpuMs,cpuMs*100/Ms(begin,end));
    }
    static async Task<int> Measure(Window w,string home) {
        var root=(Grid)w.Content;
        var count=(TextBlock)root.FindName("SmallCount");
        var pill=(Button)root.FindName("Pill");
        w.ShowActivated=false; w.Topmost=false; w.IsHitTestVisible=false;
        w.GetType().GetMethod("Fold",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(w,null);
        // Keep WPF layout and watcher paths active without displaying test results on the desktop.
        w.Left=SystemParameters.VirtualScreenLeft-w.Width-60;
        w.Top=SystemParameters.VirtualScreenTop;
        // ShowActivated=false only controls first show. Prevent automatic activation on other app exits.
        var hwnd=new WindowInteropHelper(w).EnsureHandle();
        const int ExStyle=-20, NoActivate=0x08000000;
        SetWindowStyle(hwnd,ExStyle,new IntPtr(WindowStyle(hwnd,ExStyle).ToInt64()|NoActivate));
        if ((WindowStyle(hwnd,ExStyle).ToInt64()&NoActivate)==0) throw new InvalidOperationException("test window activation guard");
        w.Loaded+=delegate {
            var tray=w.GetType().GetField("tray",BindingFlags.NonPublic|BindingFlags.Instance);
            if (tray!=null) ((System.Windows.Forms.NotifyIcon)tray.GetValue(w)).Visible=false;
        };
        w.Show();
        for(int i=0;i<120 && count.Text=="";i++) await Task.Delay(50);
        await Task.Delay(600);
        if(!pill.IsVisible || !count.IsVisible || count.Text=="" || Unread(count)!=0 || w.IsActive)
            throw new InvalidOperationException("initial folded window is not ready");

        var seen=new List<Tuple<int,long>>();
        var property=DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty,typeof(TextBlock));
        EventHandler changed=delegate {
            // Observe the text after WPF has processed its higher-priority layout/render work.
            w.Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle,(Action)delegate {
                int n=Unread(count);
                if (pill.IsVisible && count.IsVisible && count.ActualWidth>0 && count.IsArrangeValid &&
                    (seen.Count==0 || seen.Last().Item1!=n)) seen.Add(Tuple.Create(n,Tick()));
            });
        };
        property.AddValueChanged(count,changed);
        using(var self=Process.GetCurrentProcess()) {
            var before=self.TotalProcessorTime;
            long idle=Tick();
            await Task.Delay(16000); // Includes one 15-second periodic refresh in both versions.
            Cpu("idle",idle,Tick(),(self.TotalProcessorTime-before).TotalMilliseconds);
            if (Unread(count)!=0) throw new InvalidOperationException("unexpected idle result");
            var info=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,"--write") {
                UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=home,RedirectStandardOutput=true
            };
            before=self.TotalProcessorTime;
            long active=Tick();
            long[] stamps;
            using(var child=Process.Start(info)) {
                string output=await child.StandardOutput.ReadToEndAsync();
                child.WaitForExit();
                if (child.ExitCode!=0) throw new InvalidOperationException("synthetic writer failed");
                stamps=output.Split(new[]{'\n','\r'},StringSplitOptions.RemoveEmptyEntries).Select(s=>long.Parse(s)).ToArray();
            }
            Cpu("stream",active,Tick(),(self.TotalProcessorTime-before).TotalMilliseconds);
            int total=FinishTicks.Length;
            if (stamps.Length!=total+1 || stamps[total]!=FinishTicks.Sum()) throw new InvalidOperationException("incomplete write sequence");
            long last=stamps[total-1];
            // Fixed comparison window includes the fallback refresh and late processing in both builds.
            await Task.Delay(Math.Max(1,16000-(int)Ms(active,Tick())));
            Cpu("stream_plus_settle",active,Tick(),(self.TotalProcessorTime-before).TotalMilliseconds);
            while(Ms(last,Tick())<17000 && !seen.Any(p=>p.Item1==total)) await Task.Delay(65);
            await Task.Delay(350);
            property.RemoveValueChanged(count,changed);
            if (!pill.IsVisible || !count.IsVisible || w.IsActive) throw new InvalidOperationException(
                "window state pill="+pill.IsVisible+" count="+count.IsVisible+" active="+w.IsActive);
            int actual=Unread(count);
            var all=seen.FirstOrDefault(p=>p.Item1==total);
            var after=seen.FirstOrDefault(p=>p.Item2>=last && p.Item1!=0);
            Console.WriteLine("writes={0} expected={1} visible={2} missed={3} final_to_any_update_ms={4} final_to_all_ms={5} observed_after_ms={6:F0}",
                stamps[total],total,actual,total-actual,after==null ? "NA" : Ms(last,after.Item2).ToString("F0"),
                all==null ? "NA" : Ms(last,all.Item2).ToString("F0"),Ms(last,Tick()));
            Console.WriteLine("committed_ms="+String.Join(",",stamps.Take(total).Select(t=>Ms(active,t).ToString("F0"))));
            Console.WriteLine("layout_count@ms="+String.Join(",",seen.Where(p=>p.Item1!=0).Select(p=>p.Item1+"@"+Ms(active,p.Item2).ToString("F0"))));
            // v0.2 has a known 256 KiB tail restriction; report its misses as the comparison baseline.
            if (w.GetType().Assembly.GetName().Version.Minor>=3 && (actual!=total || all==null || all.Item2<last)) return 2;
            return 0;
        }
    }
    [STAThread] static int Main(string[] args) {
        Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        if(args[0]=="--write") return WriteEvents();
        int status=1;
        string home=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fixture-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(home);
        var dir=Path.Combine(home,"sessions",DateTime.Now.ToString("yyyy/MM/dd"));
        Directory.CreateDirectory(dir);
        for(int i=0;i<FinishTicks.Length;i++)
            File.WriteAllText(PathFor(dir,i),"{\"type\":\"session_meta\",\"payload\":{\"id\":\""+Guid.NewGuid()+"\",\"source\":\"vscode\"}}\n"+Record("task_started"));
        var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        app.Startup+=async delegate {
            Window w=null;
            try {
                var assembly=Assembly.LoadFrom(args[0]);
                TestProfile.Isolate(assembly,home);
                Console.WriteLine("version={0} synthetic_sessions={1} cores={2}",assembly.GetName().Version,FinishTicks.Length,Environment.ProcessorCount);
                w=(Window)Activator.CreateInstance(assembly.GetType("Orbit.Assistant"));
                status=await Measure(w,home);
            } catch(Exception ex) { Console.WriteLine(ex); }
            finally { if(w!=null) w.Close(); app.Shutdown(); }
        };
        app.Run();
        return status;
    }
}
