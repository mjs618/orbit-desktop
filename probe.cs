using System;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Reflection;
using System.IO;
using System.Runtime.InteropServices;
using System.Linq;
using System.Text;

partial class Probe
{
  static Window w;
  static bool isolated;
  static Grid content;
  [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
  [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
  [StructLayout(LayoutKind.Sequential)] struct Box { public int L,T,R,B; }
  [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd,out Box rect);
  [DllImport("user32.dll")] static extern bool PostMessageW(IntPtr hwnd,int message,IntPtr id,IntPtr key);
  [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
  [DllImport("user32.dll")] static extern IntPtr FindWindow(string cls,string text);
  static T Get<T>(string name) {return (T)content.FindName(name);}
  static async Task Click(string name) { await Click(Get<Button>(name)); }
  static async Task Click(Button button) {
    ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
    await Task.Delay(120);
  }
  static void Check(bool yes,string msg) { if (!yes) throw new Exception(msg); Console.WriteLine("ok "+msg); }
  static void Snap(string name) {
    if (!isolated) return;
    w.UpdateLayout();
    var bitmap=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);
    bitmap.Render(w);
    var png=new PngBitmapEncoder();
    png.Frames.Add(BitmapFrame.Create(bitmap));
    using (var f=File.Create(name+".png")) png.Save(f);
    Console.WriteLine("saved "+name);
  }
  static string Bar() {
    var bar=FindWindow("Shell_TrayWnd",null);
    return bar.ToString()+" visible="+IsWindowVisible(bar)+" workarea="+SystemParameters.WorkArea;
  }
  static async Task Test(string mode) {
    var orig=Bar();
    Console.WriteLine("BEFORE "+orig);
    Process target=null, alternate=null;
    string staged=null;
    try {
      if(mode=="test") {
        alternate=Process.Start("OrbitFixture.exe","Keyboard");
        alternate.WaitForInputIdle(4000);
        target=Process.Start("OrbitFixture.exe");
        target.WaitForInputIdle(4000);
        await Task.Delay(300);
        Check(target.MainWindowHandle!=IntPtr.Zero && IsIconic(target.MainWindowHandle),"test target minimized");
      }
      var a=Assembly.LoadFrom("Orbit.exe");
      if (target!=null) isolated=TestProfile.Isolate(a,Environment.GetEnvironmentVariable("CODEX_HOME"),target,alternate);
      w=(Window)Activator.CreateInstance(a.GetType("Orbit.Assistant"));
      content=(Grid)w.Content;
      if(mode=="layout") {
        string path=Path.Combine(Environment.GetEnvironmentVariable("CODEX_HOME"),"position.txt");
        Rect bounds=SystemParameters.WorkArea;
        var use=w.GetType().GetMethod("UsePosition",BindingFlags.Instance|BindingFlags.NonPublic);
        var save=w.GetType().GetMethod("RememberPosition",BindingFlags.Instance|BindingFlags.NonPublic);
        File.WriteAllText(path,(int)(bounds.Right-145)+",42");
        use.Invoke(w,new object[]{path});
        w.Show(); await Task.Delay(500);
        Check(w.ActualWidth==284 && Get<Button>("Pill").IsVisible && Math.Abs(w.Left-bounds.Right+287)<1 && Math.Abs(w.Top-42)<1,"restore compact position");
        await Click("Pill");await Task.Delay(200);
        Check(w.Left+w.Width<=bounds.Right && w.Top+w.Height<=bounds.Bottom,"expanded panel stays on screen");
        await Click("Fold");await Task.Delay(200);
        Check(Math.Abs(w.Left-bounds.Right+287)<1,"return to edge after expanding");
        w.Left=320; w.Top=65;save.Invoke(w,null); w.Close();
        w=(Window)Activator.CreateInstance(a.GetType("Orbit.Assistant"));
        content=(Grid)w.Content;
        use.Invoke(w,new object[]{path});
        w.Show(); await Task.Delay(350);
        Check(Get<Button>("Pill").IsVisible && Math.Abs(w.Top-65)<1 && Math.Abs(w.Left-320)<1,"saved position survives relaunch");
        w.Close();
        File.WriteAllText(path,"100000,100000");
        w=(Window)Activator.CreateInstance(a.GetType("Orbit.Assistant"));
        content=(Grid)w.Content;
        use.Invoke(w,new object[]{path});
        w.Show();await Task.Delay(350);
        Check(w.Left+w.Width<=bounds.Right && w.Top+w.Height<=bounds.Bottom && w.Top>=bounds.Top && w.Left>=bounds.Left,"stale display safe fallback");
        return;
      }
      w.Show();
      w.Activate();
      for(int i=0;i<50 && Get<TextBlock>("SmallCount").Text=="";i++) await Task.Delay(90);
      Check(Get<TextBlock>("SmallCount").Text!="","native render, background refresh");
      Check(Bar()==orig,"taskbar unchanged when opened");
      Console.WriteLine("AI windows "+Get<TextBlock>("Count").Text+" / "+Get<TextBlock>("Period").Text);
      await Task.Delay(300);
      Snap("home");
      await Click("Fold");
      await Task.Delay(220);
      Check(Get<Button>("Pill").IsVisible && w.Height==68,"collapsed");
      Snap("pill");
      await Click("Pill");
      await Task.Delay(210);
      Check(Get<Grid>("Panel").IsVisible && !w.ShowInTaskbar && w.Topmost,"expanded");
      if(mode=="drop") {
        w.Title="Orbit 文件拖放验收";
        w.ShowInTaskbar=true;
        w.Hide();w.Show();w.Activate();
        int unexpectedCopies=0;
        w.GetType().GetField("writeClipboard",Hidden).SetValue(w,(Action<DataObject>)(payload=>unexpectedCopies++));
        await Click("Pin"); await Click("Stash");
        string source=Path.GetFullPath("Orbit-Drop-"+Guid.NewGuid().ToString("N")+".txt");
        string another=Path.ChangeExtension(source,".md");
        File.WriteAllText(source,"local drag check");
        var from = new TextBlock { Text="拖动测试源 → 暂存区", Background=Brushes.DarkSlateBlue,Padding=new Thickness(8),
          VerticalAlignment=VerticalAlignment.Bottom,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(25,0,0,100) };
        var to = new TextBlock { Text="拖出测试目标", Background=Brushes.Teal,Padding=new Thickness(8),
          VerticalAlignment=VerticalAlignment.Bottom,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,0,26,100) };
        content.Children.Add(from);content.Children.Add(to);
        from.MouseLeftButtonDown+=delegate{
          var r=DragDrop.DoDragDrop(from,new DataObject(DataFormats.FileDrop,new[]{source}),DragDropEffects.Copy);
          if(r==DragDropEffects.Copy && Get<StackPanel>("FileRows").Children.Count==1) from.Text="拖入成功";
        };
        w.AddHandler(DragDrop.PreviewDropEvent,new DragEventHandler((s,e)=>{
          if (to.IsMouseOver || (e.GetPosition(to).X>=0 && e.GetPosition(to).Y>=0 && e.GetPosition(to).X<to.ActualWidth && e.GetPosition(to).Y<to.ActualHeight)) {
            string[] batch=(string[])e.Data.GetData(DataFormats.FileDrop);
            if (e.Effects==DragDropEffects.Copy && batch.SequenceEqual(new[]{source})) to.Text="拖出成功";
            if (e.Effects==DragDropEffects.Copy && batch.SequenceEqual(new[]{another,source})) to.Text="整组成功";
          }
        }),true);
        for(int i=0;i<1500 && to.Text!="拖出成功";i++) await Task.Delay(100);
        Check(from.Text=="拖入成功" && to.Text=="拖出成功" && File.ReadAllText(source)=="local drag check","OLE drag in and drag out, original unchanged");
        File.WriteAllText(another,"another");
        Call("AddFiles",(object)new[]{another});
        from.Text="拖动下方「拖出 / 复制 2 项」";
        to.Text="整组目标";
        for(int i=0;i<1400 && to.Text!="整组成功";i++) await Task.Delay(100);
        Check(to.Text=="整组成功" && File.ReadAllText(source)=="local drag check" && File.ReadAllText(another)=="another" && unexpectedCopies==0,"OLE group drag, both originals unchanged, no clipboard overwrite");
        return;
      }
      if (mode!="test") return;
      await Click("QuickFind");
      var query=Get<TextBox>("Query");
      await Wait(()=>query.IsVisible && query.IsKeyboardFocused,"quick search focuses input");
      var binding=BindingFlags.Instance|BindingFlags.NonPublic;
      var shortcut=w.GetType().GetMethod("SetShortcut",binding);
      Check(!(bool)w.GetType().GetField("shortcut",binding).GetValue(w),"global shortcut initially off");
      if ((bool)shortcut.Invoke(w,new object[]{true})) {
        await Click("Fold");
        PostMessageW(new System.Windows.Interop.WindowInteropHelper(w).Handle,0x312,new IntPtr(1),new IntPtr(0x4B0003));
        await Task.Delay(250);
        Check((bool)shortcut.Invoke(w,new object[]{false}) && query.IsVisible && query.IsKeyboardFocused,"register, handle WM_HOTKEY and release");
      } else Console.WriteLine("shortcut unavailable, retained existing binding");
      query.Text="零匹配_94701";
      await Task.Delay(55);
      var list=Get<StackPanel>("WindowRows");
      Check(list.Children.OfType<Button>().Count()==0,"no stale result after empty search");
      Snap("empty");
      query.Text="验收窗口 OrbitFixture";
      await Task.Delay(60);
      Check(list.Children.OfType<Button>().Count()==1,"Chinese title finds single window");
      Snap("find");
      Console.WriteLine("active before switching "+w.IsActive);
      await Click(list.Children.OfType<Button>().First());
      await Task.Delay(300);
      Check(!IsIconic(target.MainWindowHandle),"minimized test window restored");
      Console.WriteLine("expected "+target.MainWindowHandle+" observed "+GetForegroundWindow()+" active "+w.IsActive+" folded "+Get<Button>("Pill").IsVisible+" w "+new System.Windows.Interop.WindowInteropHelper(w).Handle);
      Snap("switch");
      Check(GetForegroundWindow()==target.MainWindowHandle && Get<Button>("Pill").IsVisible,"test target foreground and Orbit folded");
      w.Activate();
      await Click("Pill");
      await Click("Find");
      query.Text="临时验收窗口";
      await Task.Delay(220);
      Box oldRect,afterRect;
      Check(GetWindowRect(target.MainWindowHandle,out oldRect),"fixture rect read");
      var split=((DockPanel)list.Children.OfType<Button>().Single().Content).Children.OfType<StackPanel>().First().Children.OfType<Button>().First();
      await Click(split);
      await Task.Delay(250);
      Check(Get<Button>("UndoLayout").IsVisible && query.IsVisible && GetWindowRect(target.MainWindowHandle,out afterRect) && !oldRect.Equals(afterRect),"split button moves only fixture, keeps search open");
      await Click("UndoLayout");
      await Task.Delay(160);
      Check(!Get<Button>("UndoLayout").IsVisible && GetWindowRect(target.MainWindowHandle,out afterRect) && oldRect.Equals(afterRect),"undo split from panel");
      await Click("Stash");
      await Task.Delay(160);
      Snap("stash");
      string file=Path.GetFullPath("用例 "+Guid.NewGuid().ToString("N")+".txt");
      File.WriteAllText(file,"orbit-stage");
      var add=w.GetType().GetMethod("AddFiles",BindingFlags.Instance|BindingFlags.NonPublic);
      add.Invoke(w,new object[]{new[]{file,file}});
      await Task.Delay(100);
      var files=Get<StackPanel>("FileRows");
      Check(files.Children.Count==1,"duplicate paths merged");
      Snap("withFile");
      await Click("Find");
      query.Text=Path.GetFileNameWithoutExtension(file)+" 暂存";
      var move=w.GetType().GetMethod("MoveSelection",binding);
      Check(list.Children.Count==1 && Equals(((Button)list.Children[0]).Tag,file),"search finds exact staged file");
      move.Invoke(w,new object[]{System.Windows.Input.Key.Enter});
      Check(Get<Grid>("Files").IsVisible,"enter takes user to matching file");
      await Click(((DockPanel)files.Children[0]).Children.OfType<Button>().First());
      Check(files.Children.Count==0 && File.ReadAllText(file)=="orbit-stage","remove keeps original file");
      await Click("Undo");
      Check(files.Children.Count==1 && !Get<Button>("Undo").IsVisible,"undo last removal");
      add.Invoke(w,new object[]{new[]{file,Path.GetFullPath("."),file+"missing"}});
      Check(files.Children.Count==1,"missing files and directory skipped");
      await Click("RemoveAll");
      Check(files.Children.Count==0 && File.ReadAllText(file)=="orbit-stage","clear keeps original file");
      await Click("Undo");
      await Click("Fold"); await Click("Pill");
      Check(Get<Grid>("Files").IsVisible && files.Children.Count==1,"undo clear and reopen stash");
      await Click("RemoveAll");
      var imageMethod=w.GetType().GetMethod("StageImage",binding);
      var simulated=new DataObject();
      var drawing=new DrawingVisual();
      using (var canvas=drawing.RenderOpen()) {
        canvas.DrawRectangle(Brushes.SteelBlue,null,new Rect(0,0,320,160));
        canvas.DrawEllipse(Brushes.AliceBlue,null,new Point(87,91),33,33);
        canvas.DrawRoundedRectangle(Brushes.LightSkyBlue,null,new Rect(145,70,130,18),8,8);
      }
      var screenshot=new RenderTargetBitmap(320,160,96,96,PixelFormats.Pbgra32);
      screenshot.Render(drawing);
      screenshot.Freeze();
      simulated.SetImage(screenshot);
      await (Task)imageMethod.Invoke(w,new object[]{simulated.GetImage()});
      Check(files.Children.Count==1,"stage synthetic screenshot");
      staged=(string)((DockPanel)files.Children[0]).Tag;
      using (var stream=File.OpenRead(staged)) {
        var png=new PngBitmapDecoder(stream,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
        Check(png.Frames[0].PixelWidth==320 && png.Frames[0].PixelHeight==160,"PNG round trip");
      }
      await Task.Delay(200);
      Snap("screenshot");
      await Click("RemoveAll");await Click("Undo");
      Check(File.Exists(staged) && files.Children.Count==1,"undo screenshot removal");
      await Click("Home");
      await Click("Pin");
      Check(Get<Button>("Pin").ToolTip.ToString().Contains("取消"),"pin toggled");
      var home=Path.Combine(Directory.GetCurrentDirectory(),"meter-test","notice-"+Guid.NewGuid().ToString("N"));
      Environment.SetEnvironmentVariable("CODEX_HOME",home);
      await Click("Reload");
      await Task.Delay(250);
      Check(Get<TextBlock>("Amount").Text=="–","no quota shown when offline");
      await Click("Fold");
      string data=Path.Combine(home,"sessions",DateTime.Now.ToString("yyyy/MM/dd"));
      Directory.CreateDirectory(data);
      var method=w.GetType().GetMethod("ThreadLink",BindingFlags.Static|BindingFlags.NonPublic);
      string id=Guid.NewGuid().ToString("D");
      Check((string)method.Invoke(null,new object[]{id})=="codex://threads/"+id && method.Invoke(null,new object[]{id+"?path=bad"})==null && method.Invoke(null,new object[]{"new"})==null,"local thread link restricted to UUID");
      var names=new[]{"检查工作台的窗口切换","整理本周的学习记录","检查不同缩放比例下的中英文标题和超长窗口名称在搜索结果中是否被错误截断","生成运行日志摘要","回顾本周待办"};
      var states=new[]{"task_complete","task_complete","task_started","turn_aborted","user_message"};
      for(int k=0;k<names.Length;k++) {
        var gid=k==0 ? id : k==4 ? "invalid" : Guid.NewGuid().ToString("D");
        var fileName=Path.Combine(data,"rollout-check-"+k+".jsonl");
        var time=DateTimeOffset.UtcNow.AddMinutes(k<2 ? 0 : -k*7);
        string start=k>=2 ? "" : "{\"timestamp\":\""+time.AddSeconds(-87-k*97).ToString("O")+"\",\"type\":\"event_msg\",\"payload\":{\"type\":\"task_started\"}}\n";
        File.WriteAllText(fileName,"{\"type\":\"session_meta\",\"payload\":{\"id\":\""+gid+"\",\"cwd\":\"D:\\\\demo\\\\样例项目\",\"source\":\"vscode\"}}\n"+start+"{\"timestamp\":\""+time.ToString("O")+"\",\"type\":\"event_msg\",\"payload\":{\"type\":\""+states[k]+"\"}}\n");
        File.SetLastWriteTimeUtc(fileName,time.UtcDateTime);
        File.AppendAllText(Path.Combine(home,"session_index.jsonl"),"{\"id\":\""+gid+"\",\"thread_name\":\""+names[k]+"\"}\n");
      }
      w.GetType().GetMethod("Refresh",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(w,null);
      await Task.Delay(400);
      Check(Get<TextBlock>("SmallCount").Text.Contains("2 条新结果"),"independent completion events on pill");
      Snap("complete");
      await Click("Pill"); await Task.Delay(260);
      var sessions=Get<StackPanel>("SessionRows");
      Check(Get<Grid>("SessionPanel").IsVisible && sessions.Children.Count==5,"open activity list from pill");
      Check(sessions.Children.OfType<Button>().Count(b=>b.IsEnabled)==4,"disable missing ID");
      Check(sessions.Children.OfType<Button>().Any(b=>System.Windows.Automation.AutomationProperties.GetName(b).Contains(names[0])),"resolve Codex title using index");
      Snap("sessions");
      var marked=((DockPanel)sessions.Children.OfType<Button>().First().Content).Children.OfType<Button>().Single(b=>System.Windows.Automation.AutomationProperties.GetName(b).StartsWith("标为已读"));
      await Click(marked);
      Check(Get<TextBlock>("SmallCount").Text=="1 条新结果" && w.IsActive,"single result acknowledgement without opening client");
      await Click("Find");
      query.Text="样例项目 学习记录";
      Check(list.Children.Count==1 && ((Button)list.Children[0]).ToolTip.ToString()==names[1],"combined project and session title search");
      query.Text="样例项目";
      await Task.Delay(150);
      Snap("matches");
      await Click("Activity");
      await Click("Seen"); await Click("ActivityReload"); await Task.Delay(280);
      Check(!Get<TextBlock>("SmallCount").Text.Contains("新结果") && !Get<Button>("Seen").IsVisible,"acknowledgement remains after refresh");
      await Click("Home");
      await Click("Find");
      query.Text="临时验收窗口";
      move.Invoke(w,new object[]{System.Windows.Input.Key.Down});
      Check(list.Children.Count==1,"single result selection wraps");
      query.Clear();
      if(isolated) Check(list.Children.OfType<Button>().Count()==2,"only test windows listed");
      move.Invoke(w,new object[]{System.Windows.Input.Key.Down});
      var selected=w.GetType().GetField("selected",BindingFlags.NonPublic|BindingFlags.Instance);
      Check((int)selected.GetValue(w)==1,"keyboard selects second match");
      move.Invoke(w,new object[]{System.Windows.Input.Key.Up});
      Check((int)selected.GetValue(w)==0,"keyboard returns to first match");
      Console.WriteLine("RUNNING "+Bar());
      Check(Bar()==orig,"taskbar unchanged");
    } finally {
      if(w!=null) w.Close();
      if(staged!=null) Check(!File.Exists(staged),"temporary screenshot deleted on close");
      if(target!=null) {target.CloseMainWindow(); target.WaitForExit(3000);}
      if(alternate!=null) {alternate.CloseMainWindow(); alternate.WaitForExit(3000);}
      Check(Bar()==orig,"taskbar unchanged after exit");
    }
  }
  [STAThread] static int Main(string[] args){
    if (args.Length==0 || args[0]!="drop") Console.OutputEncoding=Encoding.UTF8;
    string home=Directory.CreateDirectory("probe-"+Guid.NewGuid().ToString("N")).FullName;
    isolated=TestProfile.Isolate(Assembly.LoadFrom("Orbit.exe"),home);
    var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
    int code=0;
    app.Startup+=async delegate{
      try {
        string mode=args.Length==0 ? "view" : args[0];
        if(mode=="glance") await Glance();
        else if(mode=="reading") await Reading();
        else if(mode=="review") await Review();
        else if(mode=="queue") await Queue();
        else if(mode=="lookup") await Lookup();
        else if(mode=="bundle") await Bundle();
        else if(mode=="background") await Background();
        else if(mode=="continuity") await Continuity();
        else if(mode=="daily") await Daily();
        else await Test(mode);
      } catch(Exception e){Console.WriteLine(e);code=1;}
      finally{app.Shutdown();}
    };
    app.Run();return code;
  }
}
