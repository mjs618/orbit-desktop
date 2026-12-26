using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;

partial class Probe
{
    const BindingFlags Hidden=BindingFlags.NonPublic|BindingFlags.Instance;
    static DataObject clipboard;
    static object Call(string method,params object[] args) { return w.GetType().GetMethod(method,Hidden).Invoke(w,args); }
    static async Task Wait(Func<bool> ready,string name)
    {
        for (int i=0;i<60 && !ready();i++) await Task.Delay(50);
        Check(ready(),name);
    }
    static Button[] Rows(string name) { return Get<StackPanel>(name).Children.OfType<Button>().ToArray(); }
    static Button FindChild(Button button,string prefix) {
        return ((DockPanel)button.Content).Children.OfType<Button>().Single(b=>AutomationProperties.GetName(b).StartsWith(prefix));
    }
    static async Task OpenFixture(string dir)
    {
        w=(Window)Activator.CreateInstance(Assembly.LoadFrom("Orbit.exe").GetType("Orbit.Assistant"));
        content=(Grid)w.Content;
        Call("UsePosition",Path.Combine(dir,"position.txt"));
        w.GetType().GetField("writeClipboard",Hidden).SetValue(w,(Action<DataObject>)(data=>clipboard=data));
        w.Show();w.Activate();
        await Wait(()=>Get<TextBlock>("SmallCount").Text.Length>0,"native panel ready");
        await Click("Pin");
    }
    static async Task Review()
    {
        var dir=Environment.GetEnvironmentVariable("CODEX_HOME");
        var bar=Bar();
        Directory.CreateDirectory(Path.Combine(dir,"sessions"));
        try {
            await OpenFixture(dir);
            var a=Record(dir,"周末骑行路线",DateTimeOffset.Now,"task_complete");
            var file=Directory.GetFiles(dir,"rollout-*"+a+".jsonl",SearchOption.AllDirectories).Single();
            string route="沿河绿道  ·  全程约 18 公里\\n\\n09:00   在图书馆南门集合\\n09:20   沿东岸绿道向北骑行\\n10:10   在湖心公园休息，补充饮用水\\n11:30   从西岸返回图书馆\\n\\n出发前\\n• 检查刹车和胎压，带好头盔\\n• 确认天气和绿道开放情况";
            File.WriteAllText(file,File.ReadAllText(file).Replace("这是独立样本的回复。\\n可从收藏或历史会话中重新查看。",route));
            var b=Record(dir,"整理读书笔记",DateTimeOffset.Now,"task_complete");
            Call("Refresh");
            await Wait(()=>Get<TextBlock>("SmallCount").Text=="2 条新结果","two unread for review");
            await Click("Activity"); await Click("PendingTab");
            await Wait(()=>Rows("SessionRows").Length==2,"pending list ready");
            await Click(FindChild(Rows("SessionRows").Single(r=>Equals(r.Tag,a)),"预览"));
            await Wait(()=>Get<Button>("ReplyStar").IsVisible && Get<Button>("ReplyNext").IsVisible,"actions available on successful preview");
            var body=Get<TextBox>("ReplyText");
            var minutes=Get<TextBox>("RemindMinutes");
            body.Select(0,4);
            await Click("ReplyStar"); await Click("ReplyRemind");
            minutes.Text="25";
            w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(w),Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.KeyDownEvent});
            Check(body.IsVisible && !minutes.IsVisible && !minutes.CanUndo && minutes.Text=="","escape dismisses only the reminder");
            await Click("ReplyRemind"); await Click("RemindNext");
            Check(Get<TextBlock>("ReminderLabel").Text=="明天 09:00" && Get<TextBlock>("StarLabel").Text=="已收藏","star and schedule from reply");
            Check(body.SelectedText=="沿河绿道" && Get<TextBlock>("SmallCount").Text=="1 条新结果","review preserves selection and other unread");
            body.Select(0,0);
            Snap("followup");
            w.Close(); w=null;
            await OpenFixture(dir); await Click("Activity"); await Click("LaterTab");
            await Wait(()=>Rows("SessionRows").Length==1 && Equals(Rows("SessionRows")[0].Tag,a),"reminder survives restart");
            await Click(FindChild(Rows("SessionRows")[0],"修改提醒"));
            Check(Get<TextBox>("RemindMinutes").IsVisible,"same editor on session row");
            await Click("RemindClose");
            await Click(FindChild(Rows("SessionRows")[0],"预览"));
            await Wait(()=>Get<Button>("ReplyRemind").IsVisible,"reminder reopened in reader");
            Check(Get<TextBlock>("StarLabel").Text=="已收藏" && Get<TextBlock>("ReminderLabel").Text=="明天 09:00","reader restores star and due time");
            await Click("ReplyRemind");
            Snap("reply-reminder");
            w.Height=480; w.UpdateLayout();
            var submit=Get<Button>("RemindCustom");
            Check(submit.TranslatePoint(new Point(0,submit.ActualHeight),w).Y<=w.ActualHeight && Get<TextBox>("ReplyText").ActualHeight>24,"short window fits editor and reply");
            w.Height=632;
            Call("SetReminder",DateTime.UtcNow.AddMilliseconds(350));
            await Wait(()=>Get<Button>("ReplyDone").IsVisible,"due while reading");
            Snap("reply-due");
            await Click("ReplyRemind"); await Click("RemindSoon");
            Check(!Get<Button>("ReplyDone").IsVisible && Get<TextBlock>("ReminderLabel").Text!="提醒","snooze in place");
            await Click("ReplyRemind"); await Click("RemindCancel");
            Check(Get<TextBlock>("ReminderLabel").Text=="提醒","cancel scheduled reminder");
            await Click("ReplyBack"); await Click("StarTab");
            await Click(FindChild(Rows("SessionRows").Single(),"稍后提醒"));
            Check(Get<TextBox>("RemindMinutes").IsVisible,"editor returns to list");
            await Click(FindChild(Rows("SessionRows").Single(),"预览"));
            await Wait(()=>Get<Button>("ReplyRemind").IsVisible,"return to starred reply");
            await Click("ReplyRemind");
            Call("SetReminder",DateTime.UtcNow.AddMilliseconds(400));
            await Click("ReplyFind");
            await Wait(()=>Get<Border>("Toast").IsVisible && Get<TextBlock>("Message").Text.Contains("到提醒时间"),"due notice during search");
            await Click("EndFind");
            Check(Get<Button>("ReplyDone").IsVisible,"second due reminder");
            Record(dir,"周末骑行路线",DateTimeOffset.Now,"task_complete",a);
            Call("Refresh");
            await Wait(()=>Get<Button>("ReplyNext").IsVisible,"new round on same thread");
            await Click("ReplyDone");
            Check(Get<TextBlock>("SmallCount").Text=="2 条新结果" && Get<TextBox>("ReplyText").Text.Contains("沿河绿道"),"complete leaves newer round unread");
            await Click("ReplyRemind");
            minutes=Get<TextBox>("RemindMinutes");
            minutes.Text="33";
            await Click("ReplyNext");
            await Wait(()=>Get<TextBox>("ReplyText").Text.Contains("独立样本"),"next opens new round");
            Check(!minutes.IsVisible && minutes.Text=="" && Get<TextBlock>("RemindName").Text=="","switch drops unsaved reminder");
            await Click("ReplyStar"); await Click("ReplyBack");
            Check(Rows("SessionRows").Length==0,"unstar removes from filtered list");
            await Click("PendingTab");
            Check(Equals(Rows("SessionRows").Single().Tag,b),"only unrelated thread remains pending");
            await Click("AllTab");
            await Click(FindChild(Rows("SessionRows").Single(r=>Equals(r.Tag,a)),"稍后提醒"));
            Call("SetReminder",DateTime.UtcNow.AddMilliseconds(200));
            await Wait(()=>Get<TextBlock>("SmallCount").Text=="1 条提醒到期","list reminder due");
            await Click(FindChild(Rows("SessionRows").Single(r=>Equals(r.Tag,b)),"稍后提醒"));
            minutes.Text="25";
            var store=Directory.GetFiles(dir,"inbox-*.dat").Single();
            using (File.Open(store,FileMode.Open,FileAccess.Read,FileShare.None))
                await Click(FindChild(Rows("SessionRows").Single(r=>Equals(r.Tag,a)),"完成提醒"));
            Check(Get<TextBlock>("Message").Text.Contains("无法保存") && minutes.Text=="25","failed completion keeps different draft");
            await Click("RemindCustom"); await Click("LaterTab");
            Check(Rows("SessionRows").Length==2 && Equals(Rows("SessionRows")[1].Tag,b),"retry schedules the original editing target");
            Check(Bar()==bar,"review leaves taskbar untouched");
        } finally { if(w!=null) w.Close(); }
    }
    static async Task Reading()
    {
        var dir=Environment.GetEnvironmentVariable("CODEX_HOME");
        var id=Record(dir,"周末观星活动计划",DateTimeOffset.Now.AddSeconds(-10),"task_complete");
        var file=Directory.GetFiles(dir,"rollout-*"+id+".jsonl",SearchOption.AllDirectories).Single();
        string first="周六  ·  山顶观景台\\n\\n18:30   在游客中心集合，清点装备。\\n19:00   沿步道前往观景台。\\n19:40   辨认北斗七星，寻找北极星。\\n20:30   尝试拍摄星轨。\\n\\n出发前确认天气和场地开放时间。\\n\\n";
        string excerpt="🔭 备用方案\r\n把活动改到室内展厅。";
        var sample=first+String.Concat(Enumerable.Repeat("行程记录 · 核对各小组到场时间。\\n",1020))+
            "附录 [Sky] · 第三处观景台\\r\\n"+excerpt.Replace("\r\n","\\r\\n");
        File.WriteAllText(file,File.ReadAllText(file).Replace("这是独立样本的回复。\\n可从收藏或历史会话中重新查看。",sample));
        var bar=Bar();
        try {
            await OpenFixture(dir);
            await Click("Activity");
            await Wait(()=>Rows("SessionRows").Length==1,"reading sample loaded");
            await Click(FindChild(Rows("SessionRows")[0],"预览"));
            await Wait(()=>Get<Button>("ReplyCopy").IsVisible,"long preview");
            var body=Get<TextBox>("ReplyText");
            var input=Get<TextBox>("ReplyQuery");
            var count=Get<TextBlock>("FindCount");
            Check(body.Text.Length>16000 && !Get<Button>("ReplySave").IsVisible,"long reply requires an excerpt to save");
            await Click("ReplySize");
            Check(body.FontSize==18 && TextBlock.GetLineHeight(body)==31,"large type and spacing");
            await Click("ReplyFind");
            Check(input.IsKeyboardFocused,"find focuses input");
            input.Text="观景台";
            await Wait(()=>count.Text=="1 / 3" && body.SelectedText=="观景台","first match visible");
            await Click("FindAfter");
            Check(count.Text=="2 / 3" && body.SelectionStart==body.Text.IndexOf("观景台。",StringComparison.Ordinal),"next match");
            var mark=Get<System.Windows.Shapes.Path>("FindMark");
            var glyph=body.GetRectFromCharacterIndex(body.SelectionStart);
            Check(!mark.Data.Bounds.IsEmpty && mark.Data.Bounds.Contains(glyph.Location) && mark.Data.Bounds.Width>45,"highlight covers visible match while typing");
            Snap("reading");
            Check((bool)Call("ReaderKey",Key.Enter,ModifierKeys.Shift) && count.Text=="1 / 3","shift enter goes back");
            Check((bool)Call("ReaderKey",Key.F3,ModifierKeys.None) && count.Text=="2 / 3","F3 advances");
            await Click("FindAfter");
            await Wait(()=>body.VerticalOffset>0 && body.GetRectFromCharacterIndex(body.SelectionStart).Top>=0 &&
                body.GetRectFromCharacterIndex(body.SelectionStart).Bottom<=body.ActualHeight,"offscreen match revealed");
            Check(Get<System.Windows.Shapes.Path>("FindMark").Data.Bounds.Width>30,"highlight has visible width");
            Check(body.SelectedText=="观景台" && Get<Border>("ReadProgress").RenderTransform.Value.M11>.9,"reading progress follows viewport");
            await Click("FindAfter");
            Check(count.Text=="1 / 3","wrap at end");
            await Click("FindBefore");
            Check(count.Text=="3 / 3","wrap at start");
            input.Text="[sky]";
            Check(body.SelectedText=="[Sky]" && count.Text=="1 / 1","literal and case insensitive");
            input.Text="无此内容";
            Check(body.SelectionLength==0 && !Get<Button>("FindAfter").IsEnabled && !Get<Button>("ReplyCopy").IsEnabled && count.Text=="无匹配","a miss cannot silently copy the entire reply");
            Check((bool)Call("ReaderKey",Key.Escape,ModifierKeys.None) && !input.IsVisible && input.Text=="" && body.IsVisible,"escape closes find only");
            Check(Get<Button>("ReplyCopy").IsEnabled,"normal copy restored on exit");
            body.ScrollToVerticalOffset(body.ExtentHeight*.5);
            await Task.Delay(130);
            int anchor=body.GetCharacterIndexFromPoint(new Point(6,4),true);
            await Click("ReplyRemind"); await Click("RemindHour");
            Check(anchor==body.GetCharacterIndexFromPoint(new Point(6,4),true),"schedule keeps long reply scroll position");
            await Click("ReplySize");
            var after=body.GetRectFromCharacterIndex(anchor);
            Check(anchor>0 && after.Top>=-24 && after.Top<=24,"type size preserves reading position");
            await Click("ReplySize");
            body.ScrollToEnd();
            await Task.Delay(120);
            int offset=body.Text.IndexOf("备用方案",StringComparison.Ordinal);
            body.Select(offset,4);
            Check((bool)Call("ReaderKey",Key.F,ModifierKeys.Control) && input.Text=="备用方案" && body.SelectedText==input.Text,"find selected text");
            await Click("EndFind");
            body.Select(body.Text.IndexOf("🔭",StringComparison.Ordinal),excerpt.Length);
            Check(Get<Button>("ReplyCopy").Content.ToString()=="复制所选" && Get<Button>("ReplySave").IsVisible,"selection changes action scope");
            await Click("ReplyCopy");
            Check(clipboard.GetText()==excerpt,"only chosen emoji and multiline excerpt copied");
            await Click("ReplySave");
            Check(Get<TextBox>("TextContent").Text==excerpt && !File.Exists(Path.Combine(dir,"snippets.dat")),"excerpt opens unsaved draft");
            await Click("Discard");
            await Click("Activity");
            await Click(FindChild(Rows("SessionRows")[0],"预览"));
            await Wait(()=>Get<Button>("ReplyCopy").IsVisible,"reopen long reply");
            Check(body.SelectionLength==0 && body.FontSize==18 && body.VerticalOffset==0,"reopen at top with session type size");
            await Click("ReplySize");
            Check(body.FontSize==14,"standard size restored");
            await Click("ReplyFind"); input.Text="时间";
            Record(dir,"第二个任务",DateTimeOffset.Now,"task_complete");
            await Wait(()=>Get<Button>("ReplyNext").IsVisible,"unread arrives while finding");
            Check(input.Text=="时间" && body.SelectedText=="时间","live updates preserve query");
            await Click("ReplyNext");
            await Wait(()=>body.Text.Contains("独立样本"),"switch to next reply");
            Check(input.Text=="" && !input.IsVisible && !input.CanUndo && body.SelectionLength==0 && count.Text=="","next reply drops previous query and highlights");
            await Click("ReplyFind");input.Text="独立";await Click("Fold");
            Check(input.Text=="" && !input.CanUndo && body.Text=="" && Get<TextBlock>("ReplyName").Text=="","fold clears search and preview");
            Check(Bar()==bar,"reading taskbar unchanged");
        } finally { if(w!=null) w.Close(); }
    }
    static async Task Daily()
    {
        var dir=Path.GetFullPath("daily-"+Guid.NewGuid().ToString("N"));
        var day=Path.Combine(dir,"sessions",DateTime.Now.ToString("yyyy/MM/dd"));
        Directory.CreateDirectory(day);
        var dat=Path.Combine(dir,"snippets.dat");
        Process first=null,second=null;
        var bar=Bar();
        try {
            first=Process.Start("OrbitFixture.exe","A"); second=Process.Start("OrbitFixture.exe","B");
            isolated=TestProfile.Isolate(Assembly.LoadFrom("Orbit.exe"),dir,first,second);
            first.WaitForInputIdle(5000); second.WaitForInputIdle(5000);
            await Task.Delay(350);
            await OpenFixture(dir);
            await Click("QuickPair");
            var query=Get<TextBox>("Query");
            query.Text="配对验收";
            await Wait(()=>Rows("WindowRows").Length==2,"both pairing fixtures found");
            var a=Rows("WindowRows").Single(r=>r.ToolTip.ToString().EndsWith(" A"));
            Box x,y,l,r2;
            Check(GetWindowRect(first.MainWindowHandle,out x),"first fixture bounds");
            Check(GetWindowRect(second.MainWindowHandle,out y),"second fixture bounds");
            await Click(a);
            query.Text="配对验收";
            await Task.Delay(120);
            Check(Rows("WindowRows").Length==1 && Rows("WindowRows")[0].ToolTip.ToString().EndsWith(" B"),"left fixture excluded from right");
            Snap("pair");
            await Click(Rows("WindowRows")[0]);
            await Wait(()=>Get<Button>("UndoLayout").IsVisible,"pair complete with undo available");
            Check(GetWindowRect(first.MainWindowHandle,out l) && GetWindowRect(second.MainWindowHandle,out r2) &&
                l.L<r2.L && l.R<=r2.L+32 && !x.Equals(l) && !y.Equals(r2),"panel placed both fixtures");
            await Click("UndoLayout");
            await Wait(()=>!Get<Button>("UndoLayout").IsVisible,"paired undo committed");
            Check(GetWindowRect(first.MainWindowHandle,out l) && GetWindowRect(second.MainWindowHandle,out r2) && x.Equals(l) && y.Equals(r2),"both previous positions restored");
            await Click("TogglePair"); await Click("TogglePair");
            Check(!Get<Grid>("PairBar").IsVisible,"cancel pair before selection");
            await Click("Home");
            string id=Guid.NewGuid().ToString("D");
            string stamp=DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");
            string file=Path.Combine(day,"rollout-test-"+id+".jsonl");
            string text="本周交付进展\n\n窗口管理已支持左右并排。选择两扇普通窗口后，各占一半工作区，原来的任务栏仍可使用。\n\n已复测\n• 两扇窗口可以一次还原\n• 手动移动后，撤销会保留新布局\n\n接下来用不同缩放比例的两台显示器验证边界。";
            File.WriteAllText(Path.Combine(dir,"session_index.jsonl"),"{\"id\":\""+id+"\",\"thread_name\":\"整理本周交付进展\"}\n");
            var header="{\"timestamp\":\""+stamp+"\",\"ordinal\":0,\"type\":\"session_meta\",\"payload\":{\"id\":\""+id+"\",\"cwd\":\"D:\\\\demo\",\"runtime_workspace_roots\":[\"D:\\\\demo\"],\"originator\":\"desktop\",\"source\":\"vscode\",\"thread_source\":\"user\",\"base_instructions\":{\"text\":\"example\"}}}\n";
            var done="{\"timestamp\":\""+stamp+"\",\"ordinal\":17,\"type\":\"event_msg\",\"payload\":{\"type\":\"task_complete\",\"turn_id\":\""+Guid.NewGuid()+"\",\"last_agent_message\":\""+text.Replace("\n","\\n")+"\",\"duration_ms\":12000}}\n";
            File.WriteAllText(file,header+done);
            await Wait(()=>Get<TextBlock>("SmallCount").Text.Contains("1 条新结果"),"watcher delivers synthetic result");
            await Click("Activity");
            Check(Get<TextBox>("ReplyText").Text=="" && !File.Exists(dat),"reply not fetched or saved on listing");
            await Click(FindChild(Rows("SessionRows").Single(),"预览"));
            await Wait(()=>Get<Button>("ReplyCopy").IsVisible,"result preview ready");
            Check(Get<TextBox>("ReplyText").Text.Replace("\r","")==text && !Get<TextBlock>("SmallCount").Text.Contains("新结果"),"preview exact response, only now acknowledge");
            await Task.Delay(2600);
            Snap("reply");
            await Click("ReplyCopy");
            Check(clipboard.GetText().Replace("\r","")==text && !File.Exists(dat),"copy reply to test sink without saving");
            await Click("ReplyBack");
            Check(Get<TextBox>("ReplyText").Text=="" && Get<Grid>("SessionPanel").IsVisible,"clear body on back");
            await Click(FindChild(Rows("SessionRows").Single(),"预览"));
            await Wait(()=>Get<Button>("ReplySave").IsVisible,"preview reopened");
            await Click("ReplySave");
            Check(Get<TextBox>("ReplyText").Text=="" && !File.Exists(dat) && Get<TextBox>("TextContent").Text.Replace("\r","")==text,"draft from preview requires explicit save");
            var title=Get<TextBox>("TextTitle");
            var body=Get<TextBox>("TextContent");
            title.Text="周报交接模板";
            body.Text="请按「已完成、待验证、下一步」整理这周的工作，总结关键证据和剩余风险。\r\n\r\n每项都标注负责人和计划完成时间，没提到的内容请保留空白。";
            string original=body.Text;
            await Click("Home");await Click("Library");
            await Click("Fold");await Click("Pill");await Task.Delay(250);
            Check(body.IsVisible && body.Text==original && !File.Exists(dat),"unsaved draft survives tab switch and folding");
            await Click("Fold");await Click("PillHome");await Click("Library");
            Check(body.IsVisible && body.Text==original && !File.Exists(dat),"planet shortcut preserves draft without saving");
            Snap("editor");
            await Click("SaveText");
            Check(File.Exists(dat) && Rows("SnippetRows").Count(b=>b.Tag!=null)==1,"saved one custom snippet");
            w.Close();w=null;
            await OpenFixture(dir);
            await Click("Library");
            Check(Rows("SnippetRows").Count(b=>b.Tag!=null)==1,"custom snippet survives restart");
            Snap("library");
            var example=Rows("SnippetRows").First(b=>b.Tag==null);
            await Click(FindChild(example,"复制"));
            Check(clipboard.GetText().Contains("交接") && !Get<Grid>("Composer").IsVisible,"copy preset without editing");
            await Click("Find");
            Get<TextBox>("Query").Text="周报 模板";
            Check(Rows("WindowRows").Length==1,"search finds saved title");
            Call("MoveSelection",Key.Enter);
            var contentBox=Get<TextBox>("TextContent");
            Check(contentBox.IsVisible && contentBox.Text==original,"open saved text by enter");
            contentBox.Text="修改后的交接说明";
            await Click("SaveText");
            await Click(Rows("SnippetRows").Single(b=>b.Tag!=null));
            Check(contentBox.Text=="修改后的交接说明","edit persists");
            await Click("DeleteText");
            Check(contentBox.IsVisible,"delete must be confirmed");
            await Click("DeleteText");await Click("ReloadText");
            Check(!Rows("SnippetRows").Any(b=>b.Tag!=null),"delete and reload from disk");
            await Click("NewText");contentBox.Text="未保存的草稿";
            await Click("SaveText");
            Check(contentBox.IsVisible && Get<TextBlock>("Message").Text.Contains("标题"),"empty title refused, draft stays");
            await Click("Discard");
            Check(contentBox.IsVisible,"dirty discard protected");
            await Click("Discard");
            await Click("Stash");
            var one=Path.Combine(dir,"工作记录.txt");
            var two=Path.Combine(dir,"复核清单.md");
            File.WriteAllText(one,"a");File.WriteAllText(two,"b");
            Call("AddFiles",(object)new[]{one,two});
            await Click("AllFiles");
            Check(((string[])clipboard.GetData(DataFormats.FileDrop)).SequenceEqual(new[]{one,two}),"batch file copy retains pick order");
            await Click("AllPaths");
            Check(clipboard.GetText()==one+Environment.NewLine+two,"batch text contains both full paths");
            var last=clipboard;
            File.Move(two,two+".moved");
            await Click("AllFiles");
            Check(last==clipboard && Get<TextBlock>("Message").Text.Contains("移走"),"no partial copy when one file missing");
            await Click("RemoveAll");
            Check(File.ReadAllText(one)=="a" && File.ReadAllText(two+".moved")=="b","both original files preserved");
            await Click("Activity");
            Get<TextBox>("SessionQuery").Text="交付";
            await Wait(()=>Rows("SessionRows").Length==1,"filtered original ready");
            await Click(FindChild(Rows("SessionRows").Single(),"预览"));
            await Wait(()=>Get<Button>("ReplyCopy").IsVisible,"read reply reopened for review");
            Check(!Get<Button>("ReplyNext").IsVisible,"no unread initially");
            Record(dir,"交付验收清单",DateTimeOffset.Now,"task_complete");
            Record(dir,"其他项目进展",DateTimeOffset.Now,"task_complete");
            await Wait(()=>Get<Button>("ReplyNext").IsVisible && Get<TextBlock>("SmallCount").Text=="2 条新结果","fresh matches while previewing");
            Check(Get<TextBox>("ReplyText").Text.Replace("\r","")==text,"new completion does not change visible text");
            Snap("next-reply");
            await Click("ReplyNext");
            await Wait(()=>Get<Button>("ReplyCopy").IsVisible && Get<TextBlock>("ReplyName").Text=="交付验收清单","next preview follows filter");
            Check(!Get<Button>("ReplyNext").IsVisible && Get<TextBlock>("SmallCount").Text=="1 条新结果","unrelated unread stays outside review");
            string broken=Record(dir,"交付异常样本",DateTimeOffset.Now,"task_complete");
            var path=Directory.GetFiles(dir,"rollout-*"+broken+".jsonl",SearchOption.AllDirectories).Single();
            File.WriteAllText(path,File.ReadAllText(path).Replace("last_agent_message","missing_reply"));
            await Wait(()=>Get<Button>("ReplyNext").IsVisible && Get<TextBlock>("SmallCount").Text=="2 条新结果","next candidate with unavailable body");
            await Click("ReplyNext");
            await Wait(()=>Get<TextBlock>("ReplyName").Text=="交付异常样本" && !Get<TextBox>("ReplyText").Text.Contains("正在读取"),"failed preview settled");
            Check(!Get<Button>("ReplyCopy").IsVisible && !Get<Button>("ReplyRemind").IsVisible && Get<TextBlock>("SmallCount").Text=="2 条新结果","failed preview leaves result unread and actions hidden");
            Check(Bar()==bar,"taskbar intact after all daily operations");
        } finally {
            if (w!=null) {
                if ((bool)w.GetType().GetField("editing",Hidden).GetValue(w)) {
                    w.GetType().GetField("editing",Hidden).SetValue(w,false);
                }
                w.Close();
            }
            foreach(var p in new[]{first,second}) if(p!=null && !p.HasExited) { p.CloseMainWindow(); p.WaitForExit(3000); }
        }
    }
}
