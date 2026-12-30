using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

partial class Probe
{
    static string Record(string dir,string title,DateTimeOffset at,string status,string id=null,string answer=null)
    {
        id=id ?? Guid.NewGuid().ToString("D");
        string day=Path.Combine(dir,"sessions",at.LocalDateTime.ToString("yyyy/MM/dd"));
        Directory.CreateDirectory(day);
        string file=Path.Combine(day,"rollout-orbit-"+id+".jsonl");
        var start="{\"type\":\"session_meta\",\"payload\":{\"id\":\""+id+"\",\"cwd\":\"D:\\\\demo\\\\项目复盘\",\"source\":\"vscode\"}}\n";
        string details=status=="task_complete" ? ",\"last_agent_message\":\""+(answer ?? "这是独立样本的回复。\\n可从收藏或历史会话中重新查看。")+"\"" : "";
        File.WriteAllText(file,start+"{\"timestamp\":\""+at.UtcDateTime.ToString("O")+"\",\"type\":\"event_msg\",\"payload\":{\"type\":\""+status+"\""+details+"}}\n");
        File.SetLastWriteTimeUtc(file,at.UtcDateTime);
        File.AppendAllText(Path.Combine(dir,"session_index.jsonl"),"{\"id\":\""+id+"\",\"thread_name\":\""+title+"\"}\n");
        return id;
    }
    static async Task Queue()
    {
        var dir=Environment.GetEnvironmentVariable("CODEX_HOME");
        var bar=Bar();
        Func<Button[]> rows=()=>Rows("SessionRows");
        Func<string,Button> row=id=>rows().Single(r=>Equals(r.Tag,id));
        Func<string,bool> ready=name=>Get<Button>(name).IsVisible && Get<Button>(name).IsEnabled;
        Func<string,bool> reading=title=>ready("ReplyCopy") && Get<TextBlock>("ReplyName").Text==title;
        const string first="周末书展 · 志愿分工", middle="周末书展 · 开幕流程", last="周末书展 · 展位地图";
        try {
            Directory.CreateDirectory(Path.Combine(dir,"sessions"));
            await OpenFixture(dir);
            await Wait(()=>!(bool)w.GetType().GetField("busy",Hidden).GetValue(w) &&
                !(bool)w.GetType().GetField("scanning",Hidden).GetValue(w),"initial scans settled before writing ordered samples");
            var now=DateTimeOffset.Now;
            var outside=Record(dir,"核对书架尺寸",now.AddMilliseconds(-30),"task_complete");
            Record(dir,last,now.AddMilliseconds(-20),"task_complete");
            Record(dir,middle,now.AddMilliseconds(-10),"task_complete",null,
                "开幕日安排\\n\\n09:00   志愿者集合，检查展位标识\\n09:30   开放入场，发放导览地图\\n10:00   绘本分享，东侧阅读角\\n11:30   旧书交换，中央长桌\\n\\n遇雨时将旧书交换移至一楼大厅，在入口更新指引。");
            var a=Record(dir,first,now,"task_complete");
            Call("Refresh");
            await Click("Activity"); await Click("UnreadTab");
            await Wait(()=>rows().Length==4 && Get<TextBlock>("SmallCount").Text=="4 条新结果","four unread before filtering");
            await Wait(()=>rows().Count(r=>AutomationProperties.GetName(r).Contains("周末书展"))==3,"all matching titles indexed");
            Get<TextBox>("SessionQuery").Text="周末书展";
            await Wait(()=>rows().Length==3,"three matching unread");
            Check(Equals(rows()[0].Tag,a),"most recent completion leads the filtered list");
            await Click("Seen");
            Check(rows().Length==0 && Get<TextBlock>("SmallCount").Text=="1 条新结果","batch affects only filtered unread");
            if (w.GetType().Assembly.GetName().Version==new Version(0,8,5,0)) {
                Check(Get<Button>("UndoSeen")==null && Get<Button>("StartReading")==null,"0.8.5 has no undo or start-reading action");
                return;
            }
            await Click("ClearSessions"); await Click("AllTab");
            await Click(FindChild(row(a),"收藏")); await Click(FindChild(row(a),"稍后提醒")); await Click("RemindNext");
            await Wait(()=>ready("UndoSeen") && !Get<Border>("Toast").IsVisible,"read undo remains across tabs and other edits");
            Snap("restore-read");
            var inboxPath=Directory.GetFiles(dir,"inbox-*.dat").Single();
            using (File.Open(inboxPath,FileMode.Open,FileAccess.Read,FileShare.None))
                await Click("UndoSeen");
            Check(ready("UndoSeen") && Get<TextBlock>("Message").Text.Contains("无法保存") &&
                Get<TextBlock>("SmallCount").Text=="1 条新结果","failed undo keeps the same receipts and retry action");
            await Click("UndoSeen");
            Check(!ready("UndoSeen") && Get<TextBlock>("SmallCount").Text=="4 条新结果","restore matching receipts once");
            Check(!Get<TextBlock>("Scope").Text.Contains("保存未完成"),"successful retry clears the error");
            Check(FindChild(row(a),"取消收藏").IsVisible && FindChild(row(a),"修改提醒").IsVisible,"undo keeps subsequent star and reminder");
            await Click("UnreadTab"); await Click(FindChild(row(outside),"标为已读"));
            var extra=Record(dir,"校对海报文案",DateTimeOffset.Now,"task_complete");
            Call("Refresh");
            await Wait(()=>rows().Length==4 && rows().Any(r=>Equals(r.Tag,extra)),"new unrelated reply arrives before reading");
            Get<TextBox>("SessionQuery").Text="周末书展";
            await Wait(()=>ready("StartReading") && !Get<Border>("Toast").IsVisible && rows().Length==3,"filtered reading available");
            Snap("queue");
            w.Height=480; w.UpdateLayout();
            Check(Get<ScrollViewer>("SessionScroll").ActualHeight>60 && Get<Button>("StartReading").ActualWidth>90 &&
                Get<Button>("UndoSeen").ActualWidth>65,"short window keeps list and both actions usable");
            w.Height=632; w.UpdateLayout();
            await Click("StartReading");
            await Wait(()=>reading(first) && ready("ReplyNext"),"start reading follows selected filter");
            await Click("ReplyNext"); await Wait(()=>reading(middle) && ready("ReplyPrev"),"second reply in order");
            await Click("ReplyNext"); await Wait(()=>reading(last) && !Get<Button>("ReplyNext").IsVisible,"stop at end of filtered results");
            var saved=File.ReadAllBytes(inboxPath);
            await Click("ReplyPrev");
            await Wait(()=>reading(middle) && ready("ReplyForward") && Get<TextBox>("ReplyText").Text.Contains("绘本分享"),"revisit exact middle reply");
            Snap("trail");
            await Click("ReplyForward");
            await Wait(()=>reading(last) && !ready("ReplyForward"),"forward stops at newest visit");
            Check(File.ReadAllBytes(inboxPath).SequenceEqual(saved),"history traversal does not rewrite read receipts");
            await Click("ReplyBack");
            Check(rows().Length==0 && ready("UndoSeen") && Get<TextBox>("SessionQuery").Text=="周末书展","return retains filter and manual undo");
            await Click("ClearSessions");
            Check(rows().Length==1 && Equals(rows()[0].Tag,extra),"automatic reading leaves nonmatching item unread");
            await Click("StarTab"); await Click(FindChild(row(a),"预览"));
            await Wait(()=>reading(first) && !Get<Button>("ReplyPrev").IsVisible && !Get<Button>("ReplyForward").IsVisible,"returning to the list clears reading history");
            await Click("ReplyBack"); await Click("UnreadTab");
            await Click("UndoSeen");
            Check(rows().Length==2 && rows().Any(r=>Equals(r.Tag,outside)),"undo single read after preview");
            await Click(FindChild(row(extra),"标为已读"));
            Check(ready("UndoSeen"),"single read can be undone before exit");
            w.Close(); w=null;
            await OpenFixture(dir); await Click("Activity"); await Click("UnreadTab");
            await Wait(()=>rows().Length==1 && Equals(rows()[0].Tag,outside) && !ready("UndoSeen"),"restored unread survives restart without undo history");
            await Click(FindChild(row(outside),"标为已读"));
            Record(dir,"核对书架尺寸",DateTimeOffset.Now,"task_complete",outside);
            Call("Refresh");
            await Wait(()=>rows().Length==1 && ready("StartReading"),"new completion in manually marked thread");
            await Click("StartReading");
            await Wait(()=>ready("ReplyCopy") && !Get<Button>("ReplyPrev").IsVisible && !Get<Button>("ReplyForward").IsVisible,"fresh reader has no history");
            await Click("ReplyBack");
            Check(rows().Length==0 && !ready("UndoSeen"),"newer read supersedes manual undo for that thread");
            Check(Bar()==bar,"queue preserves taskbar");
        } finally { if(w!=null) w.Close(); }
    }
    static async Task Continuity()
    {
        var dir=Path.GetFullPath("inbox-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        Environment.SetEnvironmentVariable("CODEX_HOME",dir);
        bool legacy=Assembly.LoadFrom("Orbit.exe").GetName().Version.Minor==4;
        var original=Bar();
        try {
            var yesterday=new DateTimeOffset(DateTime.Today.AddDays(-1).AddHours(16));
            var y=Record(dir,"昨日项目交接",yesterday,"task_complete");
            Record(dir,"评审会议待办",yesterday.AddHours(-3),"turn_aborted");
            Record(dir,"整理设备巡检记录",yesterday.AddDays(-1),"task_started");
            Record(dir,"整理培训提纲",yesterday.AddDays(-3),"task_complete");
            Record(dir,"分析每周运行数据",yesterday.AddDays(-5),"task_complete");
            await OpenFixture(dir);
            await Click("Activity");
            await Task.Delay(530);
            Check(!Get<TextBlock>("SmallCount").Text.Contains("新结果"),"first launch never floods old completions");
            bool history=Rows("SessionRows").Any(b=>Equals(b.Tag,y));
            string live=Record(dir,"检查桌面助手的提醒",DateTimeOffset.Now,"task_complete");
            Call("Refresh");
            await Wait(()=>Get<TextBlock>("SmallCount").Text.Contains("1 条新结果"),"unread before exit");
            w.Close(); w=null;
            await OpenFixture(dir);
            await Task.Delay(520);
            bool resumed=Get<TextBlock>("SmallCount").Text.Contains("新结果");
            Console.WriteLine("compared version="+w.GetType().Assembly.GetName().Version+" yesterday="+history+" unread_after_restart="+resumed);
            if (legacy) { Check(!history && !resumed,"reproduced missing history and lost unread"); return; }
            Check(history && resumed,"yesterday and unread survive");
            var columns=Get<System.Windows.Controls.Primitives.UniformGrid>("WeekBars").Children.OfType<Button>().ToArray();
            Check(Get<Grid>("WeekPanel").IsVisible && Get<TextBlock>("WeekCount").Text=="6" && columns.Length==7,"seven day totals count each conversation once");
            await Wait(()=>!Get<Border>("Toast").IsVisible,"notification fades");
            Snap("week");
            await Click(columns[5]);
            await Wait(()=>Rows("SessionRows").Length==2 && Rows("SessionRows").Any(b=>Equals(b.Tag,y)),"chart drills into yesterday only");
            await Wait(()=>AutomationProperties.GetName(Rows("SessionRows")[0]).Contains("项目交接"),"background title lookup");
            await Click(FindChild(Rows("SessionRows")[0],"预览"));
            await Wait(()=>Get<Button>("ReplyCopy").IsVisible && Get<TextBox>("ReplyText").Text.Contains("独立样本"),"yesterday preview without opening a client");
            await Click("ReplyBack");
            await Click(FindChild(Rows("SessionRows").Single(b=>Equals(b.Tag,y)),"收藏"));
            await Click("DayChip");
            Check(Rows("SessionRows").Length==6,"clear date filter");
            await Click(FindChild(Rows("SessionRows").Single(b=>Equals(b.Tag,y)),"稍后提醒"));
            Check(Get<Border>("RemindPanel").IsVisible,"schedule controls open");
            Snap("reminders");
            var minutes=Get<TextBox>("RemindMinutes");
            foreach(var input in new[]{"", "-1", "0", "2.5", "1441","99999999999"}) {
                minutes.Text=input;
                await Click("RemindCustom");
                Check(Get<Border>("RemindPanel").IsVisible && Get<Button>("LaterTab").Content.ToString().EndsWith("0"),"invalid minutes rejected: "+input);
            }
            minutes.Text="1440";await Click("RemindCustom");
            var state=w.GetType().GetField("inbox",Hidden).GetValue(w);
            var firstTimes=(System.Collections.Generic.Dictionary<string,DateTime>)state.GetType().GetField("RemindUtc").GetValue(state);
            Check(Math.Abs((firstTimes[y]-DateTime.UtcNow).TotalMinutes-1440)<0.1,"custom upper bound in minutes");
            await Click(FindChild(Rows("SessionRows").Single(b=>Equals(b.Tag,y)),"修改提醒"));
            Check(minutes.Text=="","old minutes cleared before edit");
            await Click("RemindNext");
            await Click("LaterTab");
            Check(Rows("SessionRows").Length==1 && Equals(Rows("SessionRows")[0].Tag,y),"later list limited to scheduled conversation");
            await Click("AllTab");
            var other=Record(dir,"周报二次检查",DateTimeOffset.Now,"task_complete");
            Call("Refresh");
            await Wait(()=>Get<TextBlock>("SmallCount").Text.Contains("2 条新结果"),"second unread independent");
            await Click("UnreadTab");
            var search=Get<TextBox>("SessionQuery");
            search.Text="项目复盘 周报";
            await Wait(()=>Rows("SessionRows").Length==1 && Equals(Rows("SessionRows")[0].Tag,other),"project and title filter");
            await Click("Seen");
            Check(Get<TextBlock>("SmallCount").Text=="1 条新结果" && !Get<Button>("Seen").IsVisible,"filtered batch acknowledgement leaves other unread");
            await Click("ClearSessions");
            Check(Rows("SessionRows").Length==1 && Equals(Rows("SessionRows")[0].Tag,live),"unrelated result untouched");
            await Click("Seen");
            await Click("AllTab");
            await Wait(()=>!Get<Border>("Toast").IsVisible,"list clear of schedule notice");
            Snap("history");
            w.Close();w=null;
            await OpenFixture(dir);
            await Click("Activity");
            await Wait(()=>Rows("SessionRows").Length>=7,"reopen history");
            Check(!Get<TextBlock>("SmallCount").Text.Contains("新结果"),"read receipts persisted");
            await Click("StarTab");
            Check(Rows("SessionRows").Length==1 && Equals(Rows("SessionRows")[0].Tag,y),"favorite survives restart");
            await Click("LaterTab");
            Check(Rows("SessionRows").Length==1 && Equals(Rows("SessionRows")[0].Tag,y),"scheduled reminder survives restart");
            await Click(FindChild(Rows("SessionRows")[0],"修改提醒"));
            await Click("RemindHour");
            var settings=w.GetType().GetField("inbox",Hidden).GetValue(w);
            var deadlines=(System.Collections.Generic.Dictionary<string,DateTime>)settings.GetType().GetField("RemindUtc").GetValue(settings);
            Check(Math.Abs((deadlines[y]-DateTime.UtcNow).TotalMinutes-60)<0.1,"one hour from now");
            await Click(FindChild(Rows("SessionRows")[0],"修改提醒"));
            await Click("RemindCancel");
            Check(Rows("SessionRows").Length==0,"scheduled reminder cancelled");
            await Click("StarTab");
            await Click(FindChild(Rows("SessionRows")[0],"稍后提醒"));
            await Click("RemindSoon");
            await Click(FindChild(Rows("SessionRows")[0],"修改提醒"));
            Call("SetReminder",DateTime.UtcNow.AddMilliseconds(1200));
            await Click("Fold");
            await Wait(()=>Get<TextBlock>("SmallCount").Text=="1 条提醒到期","actual dispatcher reminder reaches folded pill");
            await Task.Delay(220);
            Snap("due");
            await Click("Pill");
            await Wait(()=>Rows("SessionRows").Length==1 && Equals(Rows("SessionRows")[0].Tag,y),"due pill opens scheduled row");
            await Click(FindChild(Rows("SessionRows")[0],"推迟提醒"));
            await Wait(()=>!Get<Border>("Toast").IsVisible,"no toast obscures snooze");
            minutes=Get<TextBox>("RemindMinutes");
            minutes.Text="25";
            Snap("snooze");
            await Click("RemindCustom");
            Check(!Get<TextBlock>("SmallCount").Text.Contains("提醒") && Rows("SessionRows").Length==1,"snoozed reminder still scheduled");
            w.Close(); w=null;
            await OpenFixture(dir);
            await Click("Activity");
            Get<TextBox>("SessionQuery").Text="不会匹配";
            Call("OpenLater");
            await Wait(()=>Rows("SessionRows").Length==1 && Equals(Rows("SessionRows")[0].Tag,y),"tray later clears old search");
            settings=w.GetType().GetField("inbox",Hidden).GetValue(w);
            deadlines=(System.Collections.Generic.Dictionary<string,DateTime>)settings.GetType().GetField("RemindUtc").GetValue(settings);
            Check(Math.Abs((deadlines[y]-DateTime.UtcNow).TotalMinutes-25)<0.2,"snooze duration survived restart");
            await Click(FindChild(Rows("SessionRows")[0],"修改提醒"));
            Call("SetReminder",DateTime.UtcNow.AddMilliseconds(250));
            await Wait(()=>Get<TextBlock>("SmallCount").Text=="1 条提醒到期","same reminder can reach due again");
            await Click(FindChild(Rows("SessionRows")[0],"完成提醒"));
            Check(!Get<TextBlock>("SmallCount").Text.Contains("提醒"),"completed reminder cleared");
            await Click("Find");
            Get<TextBox>("Query").Text="收藏 昨日项目";
            await Wait(()=>Rows("WindowRows").Length==1 && Equals(Rows("WindowRows")[0].Tag,y),"global search includes stable favorite");
            await Click("Activity");
            await Click("StarTab");
            await Click(FindChild(Rows("SessionRows").Single(),"取消收藏"));
            Check(Rows("SessionRows").Length==0,"unfavorite removes only shortcut");
            w.Close();w=null;
            Record(dir,"检查桌面助手的提醒",DateTimeOffset.Now,"task_complete",live);
            await OpenFixture(dir);
            await Wait(()=>Get<TextBlock>("SmallCount").Text=="1 条新结果","new round while closed survives older receipt");
            await Click("Activity");
            await Click("LaterTab");
            Check(Rows("SessionRows").Length==0,"completed reminder not repeated on restart");
            await Click("StarTab");
            Check(Rows("SessionRows").Length==0,"unfavorite persisted");
            await Click("UnreadTab");
            Check(Rows("SessionRows").Length==1 && Equals(Rows("SessionRows")[0].Tag,live),"new completion for same thread only");
            var path=Directory.GetFiles(dir,"inbox-*.dat").Single();
            Check(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(path)).Contains(live),"no plaintext identifier in durable state");
            await Click("AllTab");
            await Click(FindChild(Rows("SessionRows").Single(b=>Equals(b.Tag,y)),"收藏"));
            w.Close(); w=null;
            var archived=Directory.GetFiles(dir,"rollout-*"+y+".jsonl",SearchOption.AllDirectories).Single();
            File.Move(archived,archived+".moved");
            File.Move(Path.Combine(dir,"session_index.jsonl"),Path.Combine(dir,"old-index.txt"));
            await OpenFixture(dir);
            await Click("Activity"); await Click("StarTab");
            await Wait(()=>Rows("SessionRows").Length==1 && AutomationProperties.GetName(Rows("SessionRows")[0]).Contains("昨日项目交接"),"favorite retains title when no longer in history");
            Check(!((DockPanel)Rows("SessionRows").Single().Content).Children.OfType<Button>().Any(b=>AutomationProperties.GetName(b).StartsWith("预览")),"no preview on saved shortcut only");
            await Click(FindChild(Rows("SessionRows")[0],"取消收藏"));
            Check(Rows("SessionRows").Length==0,"shortcut can be removed even if source is gone");
            Check(Bar()==original,"continuity taskbar unchanged");
        } finally { if (w!=null) w.Close(); }
    }
}
