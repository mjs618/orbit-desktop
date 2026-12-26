using System;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Reflection;
using System.IO;
using System.Text;
class Latency {
 [STAThread] static int Main(string[] args){
   int status=1;
   var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
   app.Startup+=async delegate{
    Window w=null;
    try {
      string home=Path.GetFullPath("latency-"+Guid.NewGuid().ToString("N"));
      string dir=Path.Combine(home,"sessions",DateTime.Now.ToString("yyyy/MM/dd"));
      Directory.CreateDirectory(dir);
      var a=Assembly.LoadFrom(args[0]);
      TestProfile.Isolate(a,home);
      var id=Guid.NewGuid();
      var file=Path.Combine(dir,"rollout-test-"+id+".jsonl");
      File.WriteAllText(file,"{\"type\":\"session_meta\",\"payload\":{\"id\":\""+id+"\",\"source\":\"vscode\"}}\n");
      w=(Window)Activator.CreateInstance(a.GetType("Orbit.Assistant"));
      var root=(Grid)w.Content;
      var count=(TextBlock)root.FindName("SmallCount");
      var fold=(Button)root.FindName("Fold");
      int delay=args.Length>1 ? int.Parse(args[1]) : 660;
      if (args.Length>1) {
        w.ShowActivated=false;
        w.Topmost=false;
        w.GetType().GetMethod("Fold",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(w,null);
        w.Left=SystemParameters.VirtualScreenLeft-w.Width-120;
        w.Loaded+=delegate {
          var tray=w.GetType().GetField("tray",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(w);
          tray.GetType().GetProperty("Visible").SetValue(tray,false);
        };
      }
      w.Show();
      for(int i=0;i<80 && count.Text=="";i++) await Task.Delay(50);
      if(count.Text=="")throw new Exception("initial load");
      if (args.Length<2) ((IInvokeProvider)new ButtonAutomationPeer(fold).GetPattern(PatternInterface.Invoke)).Invoke();
      await Task.Delay(delay);
      if(!((Button)root.FindName("Pill")).IsVisible) throw new Exception("not folded");
      var cpu=Process.GetCurrentProcess().TotalProcessorTime;
      var watch=Stopwatch.StartNew();
      File.AppendAllText(file,"{\"timestamp\":\""+DateTimeOffset.UtcNow.ToString("O")+"\",\"type\":\"event_msg\",\"payload\":{\"type\":\"task_complete\"}}\n");
      while (!count.Text.Contains("新结果") && watch.ElapsedMilliseconds<18000) await Task.Delay(20);
      if(!count.Text.Contains("新结果")) throw new Exception("completion missed");
      Console.WriteLine("phase={0}ms, version={1}, event to visible unread label={2}ms, process cpu delta={3:F0}ms",delay,a.GetName().Version,watch.ElapsedMilliseconds,(Process.GetCurrentProcess().TotalProcessorTime-cpu).TotalMilliseconds);
      status=0;
    } catch(Exception ex){Console.WriteLine(ex);}
    finally {if(w!=null) w.Close();app.Shutdown();}
   };
   app.Run();return status;
 }
}
