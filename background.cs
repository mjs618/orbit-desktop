using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

partial class Probe
{
    static void HideQuietly()
    {
        var menu=(ContextMenu)w.GetType().GetField("menu",Hidden).GetValue(w);
        var item=menu.Items.OfType<MenuItem>().Single(b=>Equals(b.Header,"隐藏到托盘"));
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }
    static async Task Glance()
    {
        var home=Environment.GetEnvironmentVariable("CODEX_HOME");
        Directory.CreateDirectory(Path.Combine(home,"sessions"));
        var bar=Bar();
        try {
            await OpenFixture(home);
            Check(!Get<Grid>("WeekPanel").IsVisible && Rows("AiList").Length==5,"no empty chart or invented clients");
            await Click(FindChild(Rows("AiList")[0],"复制"));
            Check(clipboard.GetText().Contains("交接说明"),"home template copied in memory");
            await Click("PulseAction");
            Check(Get<Grid>("LibraryList").IsVisible,"first use opens templates");
            await Click("Home");
            await Click(Rows("AiList")[1]);
            Check(Get<TextBox>("TextTitle").Text=="复核结论与证据","open a template for editing");
            await Click("Discard");
            await Click("Home");
            await Click("Fold");
            var a=Record(home,"核对星图上的方位",DateTimeOffset.Now,"task_complete");
            Record(home,"规划周末观星路线",DateTimeOffset.Now,"task_complete");
            Call("Refresh");
            await Wait(()=>Get<TextBlock>("SmallCount").Text=="2 条新结果","new entries in capsule");
            await Click("Pill");
            await Wait(()=>Rows("SessionRows").Length==2,"both sessions shown");
            await Click(FindChild(Rows("SessionRows").Single(b=>Equals(b.Tag,a)),"稍后提醒"));
            Call("SetReminder",DateTime.UtcNow.AddMilliseconds(450));
            await Click("Fold");
            await Wait(()=>Get<TextBlock>("SmallAlso").IsVisible,"deadline and unread visible together");
            await Task.Delay(530);
            Check(Get<TextBlock>("SmallCount").Text=="1 条提醒到期" && Get<TextBlock>("SmallAlso").Text=="2 条新结果" &&
                !Get<StackPanel>("SmallMeter").IsVisible,"overlapping badge counts");
            Snap("dual");
            await Click("Pill");
            Check(Get<Grid>("SessionPanel").IsVisible && Rows("SessionRows").Length==2,"text opens pending");
            await Click("Fold");
            await Click("PillHome");
            Check(Get<Grid>("Overview").IsVisible && Get<TextBlock>("SmallAlso").Text=="2 条新结果","planet opens overview without reading");
            await Task.Delay(550);
            Check(Get<TextBlock>("PulseTitle").Text=="2 个会话待处理" && Get<TextBlock>("PulseDetail").Text.Contains("1 条到期"),"home deduplicates overlaps");
            Snap("glance");
            w.Height=432;
            var scroll=Get<ScrollViewer>("AiScroll");
            scroll.ScrollToEnd();
            await Task.Delay(130);
            var last=Rows("AiList").Last();
            var y=last.TranslatePoint(new Point(),scroll).Y;
            Check(y>=0 && y+last.ActualHeight<=scroll.ActualHeight+1,"short work area can reach the last row");
            w.Height=632;
            scroll.ScrollToTop();
            await Task.Delay(100);
            await Click("PulseAction");
            await Task.Delay(90);
            var tab=Get<Button>("Activity");
            var delta=Get<Border>("TabTrack").TranslatePoint(new Point(),tab);
            Check(Math.Abs(delta.X)<=1 && Get<Button>("Seen").Content.ToString().EndsWith("2") &&
                Equals(Rows("SessionRows")[0].Tag,a),"tab aligned, due first without auto-read");
            await Click("Seen");
            await Click(FindChild(Rows("SessionRows")[0],"推迟提醒"));
            await Click("RemindHour");
            Check(Get<StackPanel>("ClearSky").IsVisible,"clear pending after snooze");
            await Click("BackToRecent");
            Check(Rows("SessionRows").Length==2,"empty-state shortcut");
            await Click("Home");
            Check(Get<TextBlock>("PulseTitle").Text.EndsWith("提醒你"),"next scheduled time");
            await Click("PulseAction");
            Check(Rows("SessionRows").Length==1 && Equals(Rows("SessionRows")[0].Tag,a),"open scheduled items");
            await Click(FindChild(Rows("SessionRows")[0],"修改提醒"));
            await Click("RemindCancel");
            await Click("Home");
            await Click("PulseAction");
            Check(Rows("SessionRows").Length==2 && !Get<Button>("Seen").IsVisible,"no pending opens recent");
            await Click("PendingTab");
            var state=w.GetType().GetField("inbox",Hidden).GetValue(w);
            var times=(Dictionary<string,DateTime>)state.GetType().GetField("RemindUtc").GetValue(state);
            times[a]=DateTime.UtcNow.AddSeconds(-1);
            Call("UpdateInbox",false);
            Check(!Get<StackPanel>("ClearSky").IsVisible && Rows("SessionRows").Length==1,"stream refresh at deadline replaces empty state");
            await Click(FindChild(Rows("SessionRows")[0],"完成提醒"));
            await Click("Home");
            var path=Directory.GetFiles(home,"rollout-*"+a+".jsonl",SearchOption.AllDirectories).Single();
            var sample=@"{""timestamp"":""TIME"",""type"":""event_msg"",""payload"":{""type"":""token_count"",""rate_limits"":{""limit_id"":""codex"",""primary"":{""used_percent"":27.5,""window_minutes"":10080,""resets_at"":RESET},""secondary"":{""used_percent"":14,""window_minutes"":300,""resets_at"":RESET}}}}";
            File.AppendAllText(path,sample.Replace("TIME",DateTimeOffset.UtcNow.ToString("O")).Replace("RESET",DateTimeOffset.Now.AddHours(3).ToUnixTimeSeconds().ToString())+"\n");
            Call("Refresh");
            await Wait(()=>Get<Grid>("QuotaPanel").IsVisible,"quota view restored when data arrives");
            await Wait(()=>!Get<Border>("Toast").IsVisible,"unobscured controls");
            Snap("quota");
            await Click("ShowWeek");
            Check(Get<Grid>("WeekPanel").IsVisible && Get<TextBlock>("WeekCount").Text=="2","weekly chart remains available");
            await Click("ShowQuota");
            await Click("Fold");
            await Task.Delay(250);
            Check(Get<Viewbox>("MiniDial").IsVisible && Get<TextBlock>("SmallAmount").Text.Contains("72"),"capsule quota returns");
            Snap("compact-quota");
            Check(Bar()==bar,"glance taskbar unchanged");
        } finally { if(w!=null) w.Close(); }
    }
    static async Task Background()
    {
        var dir=Directory.CreateDirectory("probe-"+Guid.NewGuid().ToString("N")).FullName;
        Directory.CreateDirectory(Path.Combine(dir,"sessions"));
        Environment.SetEnvironmentVariable("CODEX_HOME",dir);
        var original=Bar();
        try {
            var old=Record(dir,"昨日跟进",DateTimeOffset.Now.AddMinutes(-10),"task_complete");
            var longId=Record(dir,"持续写入的旧会话",DateTimeOffset.Now.AddHours(-4),"task_started");
            var longPath=Directory.GetFiles(dir,"rollout-*"+longId+".jsonl",SearchOption.AllDirectories).Single();
            var oldTime=File.GetLastWriteTimeUtc(longPath);
            await OpenFixture(dir);
            await Click("Activity");
            await Wait(()=>Rows("SessionRows").Any(b=>Equals(b.Tag,old)),"history loaded");
            bool baseline=w.GetType().Assembly.GetName().Version.Minor==6;
            var tips=new List<string>();
            if (!baseline) w.GetType().GetField("showTrayNotice",Hidden).SetValue(w,
                (Action<string,string>)((title,text)=>tips.Add(title+" "+text)));
            if (baseline) HideQuietly(); else await Click("Follow");
            Check(!w.IsVisible,"hidden to system tray");
            Record(dir,"中断不提醒",DateTimeOffset.Now,"turn_aborted");
            await Task.Delay(260);
            var a=Record(dir,"核对本周报表",DateTimeOffset.Now,"task_complete");
            Record(dir,"整理会议纪要",DateTimeOffset.Now,"task_complete");
            await Task.Delay(2250);
            var count=Get<TextBlock>("SmallCount").Text;
            Console.WriteLine("version="+w.GetType().Assembly.GetName().Version+" hidden_received_two="+count.Contains("2 条新结果"));
            if (baseline) {
                Check(!count.Contains("新结果"),"reproduced hidden update gap");
                return;
            }
            await Wait(()=>tips.Count>0,"completion notice received");
            Check(Get<TextBlock>("SmallCount").Text=="2 条新结果" && tips.Count==1,"two new completions coalesced");
            Check(tips[0]=="Orbit 新结果 2 条新结果，点击查看待办。","count only, no title, reply, directory or ID");
            Check(!w.IsVisible && Get<TextBox>("ReplyText").Text=="","no auto open or preview");
            var file=Directory.GetFiles(dir,"rollout-*"+a+".jsonl",SearchOption.AllDirectories).Single();
            File.AppendAllText(file,"\n");
            await Task.Delay(2000);
            Check(tips.Count==1,"same completion after another write not repeated");
            Call("OpenPending");
            await Wait(()=>Rows("SessionRows").Length==2,"only actionable rows in inbox");
            await Click(FindChild(Rows("SessionRows").Single(b=>Equals(b.Tag,a)),"稍后提醒"));
            Call("SetReminder",DateTime.UtcNow.AddMilliseconds(200));
            await Wait(()=>Get<TextBlock>("SmallCount").Text.Contains("提醒到期"),"due on an existing unread");
            await Wait(()=>!Get<Border>("Toast").IsVisible,"due notice faded");
            Check(Rows("SessionRows").Length==2 && Get<Button>("PendingTab").Content.ToString().EndsWith("2"),"overlap counted once");
            Check(Equals(Rows("SessionRows")[0].Tag,a),"due row first");
            Snap("pending");
            await Click("Seen");
            Check(Rows("SessionRows").Length==1 && Equals(Rows("SessionRows")[0].Tag,a),"marking read retains reminder");
            await Click(FindChild(Rows("SessionRows")[0],"完成提醒"));
            Check(Rows("SessionRows").Length==0,"both actions resolved");
            HideQuietly();
            await Task.Delay(250);
            Record(dir,"安静隐藏",DateTimeOffset.Now,"task_complete");
            await Task.Delay(2300);
            Check(tips.Count==1 && !Get<TextBlock>("SmallCount").Text.Contains("新结果"),"ordinary hide still pauses");
            Call("OpenPending");
            await Wait(()=>Rows("SessionRows").Length==1,"quiet catch-up on return");
            await Click("Follow");
            File.AppendAllText(file,"\n");
            await Task.Delay(1900);
            Check(tips.Count==1,"previous unread not announced on new watch");
            Record(dir,"核对本周报表",DateTimeOffset.Now,"task_complete",a);
            await Wait(()=>tips.Count==2,"new completion on read thread");
            Call("OpenPending");
            Check(Rows("SessionRows").Length==2 && Rows("SessionRows").Any(b=>Equals(b.Tag,a)),"new round reopened");
            await Click("Follow");
            Record(dir,"取消合并通知",DateTimeOffset.Now,"task_complete");
            await Wait(()=>Get<TextBlock>("SmallCount").Text=="3 条新结果","detected pending alert");
            Call("OpenPending");
            await Task.Delay(1600);
            Check(tips.Count==2 && Rows("SessionRows").Length==3,"reopen before batch cancels notification without reading");
            await Click("Follow");
            var stop=w.GetType().GetField("stopItem",Hidden).GetValue(w);
            stop.GetType().GetMethod("PerformClick").Invoke(stop,null);
            Record(dir,"已停止后台跟进",DateTimeOffset.Now,"task_complete");
            await Task.Delay(2050);
            Check(!w.IsVisible && tips.Count==2 && Get<TextBlock>("SmallCount").Text=="3 条新结果","tray stop suspends updates without reopening");
            Call("OpenPending");
            await Wait(()=>Rows("SessionRows").Length==4,"pending list catches up after stopping");
            await Click("Follow");
            using (var writer=new FileStream(longPath,FileMode.Append,FileAccess.Write,FileShare.ReadWrite|FileShare.Delete)) {
                var line="{\"timestamp\":\""+DateTimeOffset.UtcNow.ToString("O")+"\",\"type\":\"event_msg\",\"payload\":{\"type\":\"task_complete\",\"last_agent_message\":\"更新成功\"}}\n";
                var bytes=System.Text.Encoding.UTF8.GetBytes(line);
                writer.Write(bytes,0,bytes.Length);
                writer.Flush(true);
                File.SetLastWriteTimeUtc(longPath,oldTime);
                Check(File.GetLastWriteTimeUtc(longPath)==oldTime,"open writer retains old modification time");
                await Wait(()=>Get<TextBlock>("SmallCount").Text=="5 条新结果","old open log updated by length");
                await Wait(()=>tips.Count==3,"completion detected without closing writer");
                Call("OpenPending");
                await Wait(()=>Rows("SessionRows").Length==5 && Equals(Rows("SessionRows")[0].Tag,longId),"long-running thread sorted by event time");
                await Click(FindChild(Rows("SessionRows")[0],"预览"));
                await Wait(()=>Get<TextBox>("ReplyText").Text=="更新成功","preview while old log is still open");
            }
            Check(Bar()==original,"background taskbar unchanged");
        } finally { if(w!=null)w.Close(); }
    }
}
