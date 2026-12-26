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
