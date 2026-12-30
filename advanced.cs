using System;
using System.IO;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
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
    static async Task Bundle()
    {
        var dir=Environment.GetEnvironmentVariable("CODEX_HOME");
        var bar=Bar();
        var fair=Directory.CreateDirectory(Path.Combine(dir,"周末书展")).FullName;
        var draft=Directory.CreateDirectory(Path.Combine(dir,"往期书展")).FullName;
        var paths=new[]{"开幕流程.pdf","展位分布图.png","志愿者排班.xlsx","活动介绍.txt","宣传素材.zip"}
            .Select(name=>Path.Combine(fair,name)).ToArray();
        var other=Path.Combine(draft,Path.GetFileName(paths[0]));
        var sizes=new[]{384000,1835008,41984,2662,6422528,64000};
        int index=0;
        foreach (var file in paths.Concat(new[]{other}))
            using (var sample=File.Create(file)) sample.SetLength(sizes[index++]);
        try {
            await OpenFixture(dir);
            await Click("Stash");
            Snap("bundle-empty");
            var pane=Get<StackPanel>("FileRows");
            Func<DockPanel[]> rows=()=>pane.Children.OfType<DockPanel>().ToArray();
            Func<DockPanel,CheckBox> box=row=>row.Children.OfType<CheckBox>().Single();
            Func<string[]> chosen=()=>rows().Where(row=>box(row).IsChecked==true).Select(row=>(string)row.Tag).ToArray();
            Func<string,Task> toggle=async file=>{
                var control=box(rows().Single(row=>Equals(row.Tag,file)));
                var peer=new CheckBoxAutomationPeer(control);
                ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
                await Task.Delay(80);
            };
            Call("AddFiles",(object)paths);
            Check(chosen().SequenceEqual(paths),"new batch starts fully selected in list order");
            await Click("FileSelectAll");
            Check(chosen().Length==0,"clear all checks");
            await Click("FileSelectAll");
            Check(chosen().SequenceEqual(paths),"select all again");
            await Click("FileSelectAll");
            await toggle(paths[2]); await toggle(paths[2]);
            Check(chosen().Length==0 && new[]{"AllFiles","AllPaths","RemoveAll"}.All(n=>!Get<Button>(n).IsEnabled),
                "last unchecked file disables both copy actions and removal");
            await toggle(paths[3]); await toggle(paths[0]); await toggle(paths[1]);
            var selected=new[]{paths[0],paths[1],paths[3]};
            Check(chosen().SequenceEqual(selected),"subset uses row order instead of click order");
            Check(Get<TextBlock>("FileHint").Text.StartsWith("共 2") && Get<TextBlock>("FileHint").Text.EndsWith(" MB"),"selected size excludes unpicked archive");
            Snap("bundle");
            Call("AddFiles",(object)new[]{other});
            Check(rows().Length==6 && chosen().SequenceEqual(selected),"same filename in another folder does not expand selection");
            Snap("bundle-duplicates");
            await Click("Home"); await Click("Stash"); await Click("Fold"); await Click("Pill");
            Check(pane.IsVisible && chosen().SequenceEqual(selected),"selection survives navigation and fold");
            File.Move(other,other+".moved");
            await Click("AllFiles");
            Check(((string[])clipboard.GetData(DataFormats.FileDrop)).SequenceEqual(selected),"copy skips missing unselected namesake");
            await Click("AllPaths");
            Check(clipboard.GetText()==String.Join(Environment.NewLine,selected),"copy only selected paths");
            Call("FileKey",Key.C,ModifierKeys.Control);
            Check(((string[])clipboard.GetData(DataFormats.FileDrop)).SequenceEqual(selected),"keyboard copy honors selection");
            Call("FileKey",Key.C,ModifierKeys.Control|ModifierKeys.Shift);
            Check(clipboard.GetText()==String.Join(Environment.NewLine,selected),"keyboard copy selected paths");
            var previous=clipboard;
            File.Move(paths[1],paths[1]+".moved");
            await Click("AllFiles"); await Click("AllPaths");
            Check(clipboard==previous,"missing selection cannot partially overwrite clipboard");
            File.Move(paths[1]+".moved",paths[1]); File.Move(other+".moved",other);
            var order=rows().Select(row=>(string)row.Tag).ToArray();
            await Click("RemoveAll");
            Check(rows().Select(row=>(string)row.Tag).SequenceEqual(order.Except(selected)) && order.All(File.Exists),
                "remove only the checked entries and keep all originals");
            Call("FileKey",Key.C,ModifierKeys.Control);
            Check(chosen().Length==0 && clipboard==previous,"empty selection cannot fall back to remaining files");
            await Click("Undo");
            Check(rows().Select(row=>(string)row.Tag).SequenceEqual(order) && chosen().SequenceEqual(selected),
                "undo restores list order and exact selection");
            await Click(rows().Single(row=>Equals(row.Tag,paths[0])).Children.OfType<Button>().First());
            Check(chosen().SequenceEqual(selected.Skip(1)) && rows().Any(row=>Equals(row.Tag,other)),
                "single removal does not affect namesake");
            await Click("Undo");
            Check(chosen().SequenceEqual(selected),"undo single removal restores its check");
            Call("FileKey",Key.A,ModifierKeys.Control);
            Check(chosen().SequenceEqual(order),"keyboard select all");
            await Click("RemoveAll");
            Check(rows().Length==0 && order.All(File.Exists),"clear all leaves source files untouched");
            Call("AddFiles",(object)new[]{other});
            Check(chosen().SequenceEqual(new[]{other}) && !Get<Button>("Undo").IsVisible,"new batch has no stale selection or undo");
            Check(Bar()==bar,"file selection leaves taskbar unchanged");
        } finally { if(w!=null) w.Close(); }
    }
    static async Task Lookup()
    {
        var dir=Environment.GetEnvironmentVariable("CODEX_HOME");
        var bar=Bar();
        var earlier=DateTimeOffset.Now.AddMinutes(-15);
        Record(dir,"周末书展 · 展位分布图",earlier,"task_started");
        Record(dir,"周末书展 · 志愿者排班",earlier.AddMinutes(-5),"task_complete");
        Record(dir,"周末书展 · 备选场地",earlier.AddMinutes(-10),"turn_aborted");
        try {
            await OpenFixture(dir);
            var b=Record(dir,"周末书展 · 读者问答",DateTimeOffset.Now,"task_complete");
            var a=Record(dir,"周末书展 · 开场流程",DateTimeOffset.Now,"task_complete");
            var file=Directory.GetFiles(dir,"rollout-*"+a+".jsonl",SearchOption.AllDirectories).Single();
            string plan="周六  ·  城市图书馆中庭\\n\\n09:00   志愿者到场，布置入口导览牌\\n09:30   开放签到，发放阅读地图\\n10:00   主持人介绍参展书店\\n10:15   第一场作者分享\\n\\n开场前再确认一次话筒和投影。";
            File.WriteAllText(file,File.ReadAllText(file).Replace("这是独立样本的回复。\\n可从收藏或历史会话中重新查看。",plan));
            Record(dir,"周末骑行路线",DateTimeOffset.Now,"task_complete");
            Call("Refresh");
            var count=Get<TextBlock>("SmallCount");
            await Wait(()=>count.Text=="3 条新结果","three unread before search");
            await Click("Find");
            var query=Get<TextBox>("Query");
            var kinds=Get<System.Windows.Controls.Primitives.UniformGrid>("SearchKinds");
            Func<Button[]> hits=()=>Rows("WindowRows");
            Func<object> current=()=>hits()[(int)w.GetType().GetField("selected",Hidden).GetValue(w)].Tag;
            Check(kinds.IsVisible && hits().Length==0,"blank combined search discloses no session titles");
            await Click("SearchSessions");
            await Wait(()=>hits().Length==6,"browse sessions without typing");
            query.Text="书展 复盘";
            await Wait(()=>hits().Length==5 && !Get<Border>("Toast").IsVisible,"project and title narrow session results");
            Check(count.Text=="3 条新结果","search does not mark results read");
            Snap("lookup");
            await Click(FindChild(hits().Single(row=>Equals(row.Tag,a)),"预览"));
            var body=Get<TextBox>("ReplyText");
            var next=Get<Button>("ReplyNext");
            await Wait(()=>body.IsVisible && body.Text.Contains("阅读地图") && next.IsVisible,"search preview with matching unread");
            Check(!query.IsVisible && count.Text=="2 条新结果","preview acknowledges only selected result");
            Snap("lookup-preview");
            w.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(w),Environment.TickCount,Key.Escape){RoutedEvent=Keyboard.KeyDownEvent});
            await Wait(()=>query.IsKeyboardFocused && Equals(current(),a),"escape returns to selected result after reordering");
            Check(query.Text=="书展 复盘" && hits().Length==5 && body.Text=="","return preserves terms and clears reply");
            Call("SearchKey",Key.Enter,ModifierKeys.Control);
            await Wait(()=>body.Text.Contains("阅读地图") && next.IsVisible,"control enter reopens selected result");
            await Click("ReplyNext");
            await Wait(()=>Get<TextBlock>("ReplyName").Text=="周末书展 · 读者问答" && Get<Button>("ReplyCopy").IsVisible,"next unread obeys search");
            Check(!next.IsVisible && count.Text=="1 条新结果","unrelated unread excluded");
            await Click("ReplyBack");
            Check(query.IsVisible && query.Text=="书展 复盘" && Equals(current(),b),"back selects latest preview");
            query.Clear();
            Check(hits().Length==6,"session category survives preview");
            await Click("SearchWindows");
            Check(hits().Length==0,"windows exclude sessions");
            query.Text="读者问答";
            Check(query.IsUndoEnabled,"undo available during editing");
            Snap("lookup-empty");
            await Click("SearchWider");
            Check(Equals(hits().Single().Tag,b) && query.Text=="读者问答","expand empty category without losing query");
            query.Clear();
            await Click("SearchTexts");
            Check(hits().Length==5,"browse built-in prompts");
            Snap("lookup-texts");
            await Click(FindChild(hits()[0],"复制"));
            Check(clipboard.GetText().Contains("给下一位接手的人") && query.IsVisible,"copy prompt without leaving results");
            Call("SearchKey",Key.Enter,ModifierKeys.Control);
            Check(query.IsVisible && !Get<Grid>("Composer").IsVisible,"preview shortcut never runs a prompt action");
            var note=Path.Combine(dir,"书展清单.txt");
            File.WriteAllText(note,"准备签到表");
            Call("AddFiles",(object)new[]{note});
            await Click("SearchFiles");
            Check(Equals(hits().Single().Tag,note),"browse only staged files");
            await Click(FindChild(hits().Single(),"复制文件"));
            Check(((string[])clipboard.GetData(DataFormats.FileDrop)).SequenceEqual(new[]{note}) && query.IsVisible,"copy only selected file in place");
            var last=clipboard;
            File.Move(note,note+".moved");
            await Click(FindChild(hits().Single(),"复制文件"));
            Check(last==clipboard && Get<TextBlock>("Message").Text.Contains("移走"),"missing staged file preserves clipboard");
            query.Text="书展";
            await Click("SearchAll");
            Check(hits().Length==6 && hits().Any(r=>Equals(r.Tag,note)),"combined search spans sessions and files");
            await Click("SearchSessions"); await Click("TogglePair");
            Check(!kinds.IsVisible && hits().Length==0,"pairing accepts only windows");
            await Click("TogglePair"); await Click("SearchSessions");
            for(int i=0;i<12;i++) Record(dir,"摄影笔记 "+i,earlier.AddMinutes(-20-i),"task_complete");
            Call("Refresh");
            await Wait(()=>hits().Length==18,"long list refreshes without keywords");
            var scroll=Get<ScrollViewer>("Results");
            scroll.ScrollToEnd();
            await Wait(()=>scroll.VerticalOffset>0,"scrolled to older results");
            double previous=scroll.VerticalOffset;
            Call("UpdateInbox",true);
            await Task.Delay(160);
            Check(Math.Abs(previous-scroll.VerticalOffset)<1,"passive refresh preserves mouse scroll");
            var oldest=hits().Last().Tag;
            await Click(FindChild(hits().Last(),"预览"));
            await Wait(()=>body.IsVisible && Get<Button>("ReplyCopy").IsVisible,"preview scrolled result");
            await Click("ReplyBack");
            Check(Equals(current(),oldest) && scroll.VerticalOffset>0,"restore selection in long search");
            query.Text="未读";
            var item=hits().Single().CommandParameter;
            var items=Array.CreateInstance(item.GetType(),1);
            items.SetValue(item,0);
            Call("Acknowledge",items);
            Call("UpdateInbox",true);
            Check(hits().Length==0,"read receipt immediately removes unread-only hit");
            query.Text="读者问答";
            await Click("Fold"); await Click("PillHome"); await Click("Find");
            Check(query.Text=="" && !query.CanUndo && query.IsUndoEnabled && kinds.IsVisible && hits().Length==0,"fold clears lookup terms, undo and category");
            Check(Bar()==bar,"search preserves taskbar");
        } finally { if(w!=null) w.Close(); }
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
            await Click("ReplyPrev");
            await Wait(()=>Get<Button>("ReplyForward").IsEnabled && !Get<Button>("ReplyCopy").IsVisible &&
                Get<TextBox>("ReplyText").Text.Contains("已更新"),"changed file cannot substitute a new round for an earlier reply");
            await Click("ReplyForward");
            await Wait(()=>Get<Button>("ReplyCopy").IsVisible && Get<TextBox>("ReplyText").Text.Contains("独立样本"),"recover from unavailable history");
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
            body.ScrollToEnd();
            await Wait(()=>body.VerticalOffset>0,"long reply scrolled before leaving");
            double returnOffset=body.VerticalOffset;
            await Click("ReplyNext");
            await Wait(()=>body.Text.Contains("独立样本"),"switch to next reply");
            Check(input.Text=="" && !input.IsVisible && !input.CanUndo && body.SelectionLength==0 && count.Text=="","next reply drops previous query and highlights");
            Check((bool)Call("ReaderKey",Key.Left,ModifierKeys.Alt),"Alt Left returns through reading history");
            await Wait(()=>body.Text.Length>16000 && Math.Abs(returnOffset-body.VerticalOffset)<2,"restore previous long reply reading position");
            Check((bool)Call("ReaderKey",Key.Right,ModifierKeys.Alt),"Alt Right advances through reading history");
            await Wait(()=>body.Text.Contains("独立样本") && body.VerticalOffset==0,"restore next short reply at top");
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
            await Click("PairStacked");
            Check(Get<TextBlock>("LeftSlot").Text.Contains("上方") && !Get<Button>("SwapPair").IsVisible,"vertical slots before pairing");
            var a=Rows("WindowRows").Single(r=>r.ToolTip.ToString().EndsWith(" A"));
            Box x,y,l,r2;
            Check(GetWindowRect(first.MainWindowHandle,out x),"first fixture bounds");
            Check(GetWindowRect(second.MainWindowHandle,out y),"second fixture bounds");
            await Click(a);
            await Click("PairWideLeft");
            Check(Get<TextBlock>("RightSlot").Text.Contains("右侧") && Get<TextBlock>("LeftSlot").Text.EndsWith(" A"),"changing layout preserves the first window title");
            query.Text="配对验收";
            await Task.Delay(120);
            Check(Rows("WindowRows").Length==1 && Rows("WindowRows")[0].ToolTip.ToString().EndsWith(" B"),"left fixture excluded from right");
            Snap("pair");
            await Click(Rows("WindowRows")[0]);
            await Wait(()=>Get<Button>("UndoLayout").IsVisible,"pair complete with undo available");
            Check(GetWindowRect(first.MainWindowHandle,out l) && GetWindowRect(second.MainWindowHandle,out r2) &&
                l.L<r2.L && l.R<=r2.L+32 && !x.Equals(l) && !y.Equals(r2) && l.R-l.L>1.7*(r2.R-r2.L),"panel placed both fixtures with wide left preset");
            Check(Get<Button>("SwapPair").IsVisible,"pair controls available");
            await Click("SwapPair");
            await Wait(()=>GetWindowRect(first.MainWindowHandle,out l) && GetWindowRect(second.MainWindowHandle,out r2)
                && l.L>r2.L && r2.R-r2.L>1.7*(l.R-l.L),"swap keeps wide side in panel");
            await Click("PairStacked");
            await Wait(()=>GetWindowRect(first.MainWindowHandle,out l) && GetWindowRect(second.MainWindowHandle,out r2)
                && l.T>r2.T && l.L==r2.L,"stacked layout keeps new order");
            await Click("PairWideRight");
            await Wait(()=>GetWindowRect(first.MainWindowHandle,out l) && GetWindowRect(second.MainWindowHandle,out r2)
                && l.L>r2.L && l.R-l.L>1.7*(r2.R-r2.L),"wide right keeps new order");
            await Task.Delay(180);
            Check(Rows("WindowRows").All(row=>AutomationProperties.GetName(row).Contains(row.ToolTip.ToString().EndsWith(" A") ? "右侧" : "左侧")),"windows from the same application show swapped sides");
            Snap("layouts");
            await Click("UndoLayout");
            await Wait(()=>!Get<Button>("UndoLayout").IsVisible && !Get<Button>("PairEqual").IsVisible,"paired undo committed");
            Check(GetWindowRect(first.MainWindowHandle,out l) && GetWindowRect(second.MainWindowHandle,out r2) && x.Equals(l) && y.Equals(r2),"both previous positions restored");
            await Click("TogglePair"); await Click("TogglePair");
            Check(!Get<Grid>("PairBar").IsVisible,"cancel pair before selection");
            await Click("TogglePair"); await Click("PairStacked");
            await Click(Rows("WindowRows").Single(r=>r.ToolTip.ToString().EndsWith(" A")));
            Check(first.CloseMainWindow() && first.WaitForExit(3000),"selected fixture closed");
            await Click(Rows("WindowRows").Single(r=>r.ToolTip.ToString().EndsWith(" B")));
            await Wait(()=>Get<TextBlock>("LeftSlot").Text=="选择上方窗口" && Rows("WindowRows").Length==1,"closed first choice resets picker without losing layout");
            Check(GetWindowRect(second.MainWindowHandle,out r2) && y.Equals(r2),"other window stays in place");
            await Click("TogglePair");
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
