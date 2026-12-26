using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Orbit;
class Test {
 static WinItem W(string app,string title) { return new WinItem { App=app,Title=title }; }
 static void Expect(List<WinItem> windows,string query,params int[] indices) {
  var result=WindowList.Search(windows,query);
  if(!result.SequenceEqual(indices.Select(i=>windows[i]))) throw new Exception("Search failed: "+query);
 }
 [STAThread]
 static int Main() {
 var items=new List<WinItem>{
    W("Other","in Codex"), W("Codex Tools","a"), W("Codex","test"), W("Test","Codex"),
    W("Chrome","论文 文献"), W("Edge","文献 论文"), W("Notepad","测试"), W("微信","消息"),
    W("文件资源管理器","目录"), W("VS Code","edit"), W("Fake","not a browser")
 };
 Expect(items," codEX ",2,3,1,0);
 Expect(items,"浏览器",4,5);
 Expect(items,"论文　 浏览器",4,5);
 Expect(items,"论文 文献",4,5);
 Expect(items,"文献 论文",5,4);
 Expect(items,"记事本 测试",6);
 Expect(items,"Wx",7);
 Expect(items,"微信",7);
 Expect(items,"资源管理器",8);
 Expect(items,"vscode",9);
 Expect(items,"谷歌 消息");
 Expect(items,"  \t",Enumerable.Range(0,items.Count).ToArray());
 Expect(items,null,Enumerable.Range(0,items.Count).ToArray());
 Console.WriteLine("Search cases passed");
 using(var fixture=Process.Start("OrbitFixture.exe")) {
 try {
 fixture.WaitForInputIdle(4000);
 uint owner=(uint)fixture.Id;
 WindowList.IncludeProcess=pid=>pid==owner;
 var t=Stopwatch.StartNew();
 for(int i=0;i<3;i++) {
 t.Restart(); var w=WindowList.Read();
 Console.WriteLine("{0} ms: {1} test windows, {2} icons",t.ElapsedMilliseconds,w.Count,w.Count(a=>a.Icon!=null));
 if(w.Count!=1 || w[0].Pid!=owner || w[0].Handle!=fixture.MainWindowHandle) return 1;
 if(w.Count==0 || w.Select(a=>a.Handle).Distinct().Count()!=w.Count || w.Any(a=>a.Icon!=null&&!a.Icon.IsFrozen)||WindowList.Activate(null).Result||WindowList.Activate(new WinItem{Handle=IntPtr.Zero}).Result) return 1;
 }
 ReadBench.Run();
 return 0;
 } finally { if(!fixture.HasExited) { fixture.CloseMainWindow(); fixture.WaitForExit(3000); } }
 }
 }
}
