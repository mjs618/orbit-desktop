using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace Orbit
{
    sealed partial class Assistant
    {
        readonly DateTime started=DateTime.UtcNow;
        readonly DispatcherTimer alarm=new DispatcherTimer();
        readonly HashSet<string> missingIds=new HashSet<string>();
        sealed class ReadMark {
            public string Id,Anonymous;
            public DateTime Before,Applied;
        }
        readonly List<ReadMark> undoSeen=new List<ReadMark>();
        readonly List<SessionItem> catalog=new List<SessionItem>();
        MeterInfo archive=new MeterInfo();
        SessionStore inboxStore;
        SessionState inbox=new SessionState();
        SessionItem reminder;
        string inboxHome,storeError,titleKey;
        Dictionary<string,string> titles=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        DateTime lastHistory;
        int unread,due,scope,showCount=16;
        bool scanning,rescan,loadingTitles,storeStale;
        Button[] filters;
        readonly Forms.ToolStripMenuItem pendingItem=new Forms.ToolStripMenuItem("待办");
        readonly Forms.ToolStripMenuItem stopItem=new Forms.ToolStripMenuItem("停止后台跟进") { Visible=false };
        readonly DispatcherTimer batch=new DispatcherTimer();
        readonly HashSet<string> announced=new HashSet<string>();
        Action<string,string> showTrayNotice;
        DateTime followSince,lastBalloon;
        bool following;

        void WireInbox()
        {
            filters=new[]{Btn("AllTab"),Btn("UnreadTab"),Btn("StarTab"),Btn("LaterTab"),Btn("PendingTab")};
            Btn("Follow").Click+=delegate { FollowResults(); };
            batch.Tick+=delegate { FlushResults(); };
            Btn("ShowWeek").Click+=delegate { showWeek=true; DrawWeek(); };
            Btn("ShowQuota").Click+=delegate { showWeek=false; DrawWeek(); };
            Btn("WeekAll").Click+=delegate { OpenDay(null); };
            Btn("BackToRecent").Click+=delegate { OpenDay(null); };
            Btn("PulseAction").Click+=delegate {
                if (due+unread>0) { OpenPending(); return; }
                if (inbox.RemindUtc.Count>0) { OpenLater(); return; }
                if (catalog.Any(s=>s.Updated!=DateTime.MinValue)) OpenDay(null);
                else Page(4);
            };
            Btn("DayChip").Click+=delegate { ClearDay(); };
            foreach (var b in filters) b.Click+=delegate { ChooseScope(Array.IndexOf(filters,b)); };
            Btn("ActivityReload").Click+=delegate {
                if (storeStale && inboxStore!=null) {
                    try {
                        var state=inboxStore.Load();
                        if (state.SinceUtc!=default(DateTime)) { inbox=state; storeStale=false; }
                        else Notify("状态文件已移走，请重启后再试");
                    } catch (InvalidOperationException ex) { Notify(ex.Message); }
                }
                Refresh(); titleKey=null; ScanHistory(true);
            };
            Btn("ClearSessions").Click+=delegate { Box("SessionQuery").Clear(); Box("SessionQuery").Focus(); };
            Box("SessionQuery").TextChanged+=delegate { if (page==3 && reply==null) { CloseReminder(); ResetList(); } };
            Btn("StartReading").Click+=delegate { OpenUnread(); };
            Btn("Seen").Click+=delegate { MarkSeen(VisibleItems()); };
            Btn("UndoSeen").Click+=delegate { RestoreUnread(); };
            Btn("RemindClose").Click+=delegate { CloseReminder(); };
            Btn("RemindSoon").Click+=delegate { SetReminder(DateTime.UtcNow.AddMinutes(10)); };
            Btn("RemindHour").Click+=delegate { SetReminder(DateTime.UtcNow.AddHours(1)); };
            Btn("RemindNext").Click+=delegate { SetReminder(DateTime.Today.AddDays(1).AddHours(9).ToUniversalTime()); };
            Btn("RemindCustom").Click+=delegate { CustomReminder(); };
            Box("RemindMinutes").PreviewKeyDown+=(sender,e)=>{
                if (e.Key==Key.Enter) { e.Handled=true; CustomReminder(); }
            };
            Btn("RemindCancel").Click+=delegate { SetReminder(null); };
            alarm.Tick+=delegate { UpdateInbox(); };
        }

        void CustomReminder()
        {
            var input=Box("RemindMinutes");
            int minutes;
            if (!Int32.TryParse(input.Text.Trim(),System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,out minutes) || minutes<1 || minutes>1440) {
                Notify("请输入 1 至 1440 的整数分钟数");
                input.Focus(); input.SelectAll();
                return;
            }
            SetReminder(DateTime.UtcNow.AddMinutes(minutes));
        }

        void OpenLater() { OpenScope(3); }
        void OpenPending() { OpenScope(4); }
        void OpenScope(int index)
        {
            if (closing) return;
            Open();
            Box("SessionQuery").Clear();
            dayFilter=null;
            scope=index;
            Page(3);
        }

        void FollowResults()
        {
            if (closing || !IsVisible) return;
            followSince=DateTime.UtcNow;
            following=true;
            stopItem.Visible=true;
            Fold(); Hide();
            Fetch(false);
        }
        void StopFollowing()
        {
            if (!following) return;
            following=false;
            batch.Stop();
            stopItem.Visible=false;
            announced.Clear();
            lastBalloon=DateTime.MinValue;
            DrawTray();
        }
        bool NeedsNotice(SessionItem s)
        {
            return NewResult(s) && s.Completed.Value.ToUniversalTime()>followSince && !announced.Contains(Receipt(s));
        }
        void QueueResults()
        {
            if (!following || IsVisible || batch.IsEnabled || !catalog.Any(NeedsNotice)) return;
            double remaining=8000-(DateTime.UtcNow-lastBalloon).TotalMilliseconds;
            batch.Interval=TimeSpan.FromMilliseconds(Math.Max(1250,Math.Min(8000,remaining)));
            batch.Start();
        }
        void FlushResults()
        {
            batch.Stop();
            if (closing || !following || IsVisible) return;
            // Recheck when the batch closes. A new round can supersede an earlier completion.
            var items=catalog.Where(NeedsNotice).ToList();
            if (items.Count==0) return;
            foreach (var s in items) announced.Add(Receipt(s));
            lastBalloon=DateTime.UtcNow;
            showTrayNotice("Orbit 新结果",items.Count+" 条新结果，点击查看待办。");
        }
        void DrawTray()
        {
            tray.Text=(following ? "Orbit · 后台跟进中" : Title)+(due+unread==0 ? "" : " · "+due+" 条到期提醒，"+unread+" 条新结果");
            pendingItem.Text="待办 · "+catalog.Count(IsPending);
            laterItem.Text="稍后提醒"+(due>0 ? " · "+due+" 条到期" : inbox.RemindUtc.Count>0 ? " · "+inbox.RemindUtc.Count+" 条" : "");
        }

        void StartInbox()
        {
            var home=Meter.Home();
            if (inboxHome==home) return;
            CloseReply(true);
            undoSeen.Clear();
            inboxHome=home;
            archive=new MeterInfo();
            lastHistory=DateTime.MinValue;
            titles.Clear(); titleKey=null;
            missingIds.Clear(); catalog.Clear(); alarm.Stop();
            inbox=new SessionState { SinceUtc=started };
            storeStale=false;
            storeError=null;
            inboxStore=null;
            if (positionFile==null) return;
            try {
                string key;
                using (var hash=SHA256.Create())
                    key=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Path.GetFullPath(home).TrimEnd('\\').ToUpperInvariant())),0,10).Replace("-","");
                var store=new SessionStore(Path.Combine(Path.GetDirectoryName(positionFile),"inbox-"+key+".dat"));
                var state=store.Load();
                if (state.SinceUtc==default(DateTime)) { state.SinceUtc=started; store.Save(state); }
                inboxStore=store;
                inbox=state;
            } catch (InvalidOperationException ex) { storeError=ex.Message; }
              catch (ArgumentException) { storeError="会话目录不可用"; }
        }

        // Apply a change only after the protected snapshot has been committed.
        bool ChangeInbox(Action<SessionState> change)
        {
            var next=new SessionState { SinceUtc=inbox.SinceUtc };
            foreach (var entry in inbox.Stars) next.Stars.Add(entry.Key,entry.Value);
            foreach (var entry in inbox.RemindUtc) next.RemindUtc.Add(entry.Key,entry.Value);
            var cutoff=DateTime.UtcNow.AddDays(-8);
            foreach (var entry in inbox.ReadUtc.Where(e=>e.Value>cutoff)) next.ReadUtc.Add(entry.Key,entry.Value);
            change(next);
            try {
                if (inboxStore!=null) inboxStore.Save(next);
                else if (storeError!=null) Notify("本次修改仅在运行期间有效，原文件已保留");
                inbox=next;
                storeStale=false;
                RebuildCatalog();
                return true;
            } catch (InvalidOperationException e) { storeStale=true; Notify(e.Message); return false; }
        }
        static string Receipt(SessionItem s) { return s.Id+"@"+s.Completed.GetValueOrDefault().Ticks; }
        bool NewResult(SessionItem s)
        {
            if (s.State!="本轮结束" || !s.Completed.HasValue) return false;
            var when=s.Completed.Value.ToUniversalTime();
            if (when<=inbox.SinceUtc || when>DateTime.UtcNow) return false;
            if (String.IsNullOrEmpty(s.Id)) return !missingIds.Contains(Receipt(s));
            DateTime read;
            return !inbox.ReadUtc.TryGetValue(s.Id,out read) || when>read;
        }
        void Acknowledge(IEnumerable<SessionItem> items)
        {
            RecordRead(items,false);
        }
        void MarkSeen(IEnumerable<SessionItem> items)
        {
            RecordRead(items,true);
            UpdateInbox();
        }
        void RecordRead(IEnumerable<SessionItem> items,bool manual)
        {
            var list=items.Where(NewResult).ToArray();
            if (list.Length==0) return;
            var prior=inbox.ReadUtc;
            if (!ChangeInbox(state=>{
                foreach (var s in list)
                    if (!String.IsNullOrEmpty(s.Id)) state.ReadUtc[s.Id]=s.Completed.Value.ToUniversalTime();
            })) return;
            if (manual) undoSeen.Clear();
            foreach (var s in list) {
                bool anonymous=String.IsNullOrEmpty(s.Id);
                if (anonymous) missingIds.Add(Receipt(s));
                if (!manual) continue;
                DateTime before;
                prior.TryGetValue(s.Id ?? "",out before);
                undoSeen.Add(new ReadMark { Id=s.Id, Before=before, Applied=s.Completed.Value.ToUniversalTime(),
                    Anonymous=anonymous ? Receipt(s) : null });
            }
        }
        void PruneReadMarks()
        {
            // A later completion can replace a receipt while this panel is open.
            undoSeen.RemoveAll(mark=>{
                if (mark.Anonymous!=null) return !missingIds.Contains(mark.Anonymous);
                DateTime read;
                return !inbox.ReadUtc.TryGetValue(mark.Id,out read) || read!=mark.Applied;
            });
        }
        void RestoreUnread()
        {
            PruneReadMarks();
            if (undoSeen.Count==0) { RenderSessions(); return; }
            if (!ChangeInbox(state=>{
                foreach (var mark in undoSeen.Where(m=>m.Anonymous==null)) {
                    if (mark.Before==default(DateTime)) state.ReadUtc.Remove(mark.Id);
                    else state.ReadUtc[mark.Id]=mark.Before;
                }
            })) return;
            foreach (var mark in undoSeen.Where(m=>m.Anonymous!=null)) missingIds.Remove(mark.Anonymous);
            undoSeen.Clear();
            UpdateInbox();
            Notify("已撤销上次标为已读的操作");
        }
        void ToggleStar(SessionItem item,string title)
        {
            if (ChangeInbox(state=>{
                if (!state.Stars.Remove(item.Id)) state.Stars.Add(item.Id,title);
            })) UpdateInbox();
        }
        void CloseReminder()
        {
            reminder=null;
            UI<Border>("RemindPanel").Visibility=Visibility.Collapsed;
            Txt("RemindName").Text="";
            Box("RemindMinutes").Clear();
        }
        void ShowReminder(SessionItem item)
        {
            if (reminder!=null && reminder.Id==item.Id) { CloseReminder(); return; }
            var panel=UI<Border>("RemindPanel");
            var host=UI<Grid>(reply==null ? "SessionPanel" : "ReplyPanel");
            if (panel.Parent!=host) {
                ((Grid)panel.Parent).Children.Remove(panel);
                host.Children.Add(panel);
            }
            UI<Border>("Toast").Visibility=Visibility.Collapsed;
            reminder=item;
            DateTime when;
            bool overdue=inbox.RemindUtc.TryGetValue(item.Id,out when) && when<=DateTime.UtcNow;
            Txt("RemindName").Text=(overdue ? "再次提醒 · " : "提醒我看 · ")+NameOf(item);
            Box("RemindMinutes").Clear();
            Btn("RemindCancel").Visibility=ShowIf(inbox.RemindUtc.ContainsKey(item.Id));
            panel.Visibility=Visibility.Visible;
        }
        void CompleteReminder(SessionItem item)
        {
            if (DueTime(item)!=DateTime.MaxValue) SaveReminder(item,null);
        }
        void SetReminder(DateTime? time)
        {
            SaveReminder(reminder,time);
        }
        void SaveReminder(SessionItem target,DateTime? time)
        {
            if (target==null) return;
            if (!ChangeInbox(state=>{
                if (time.HasValue) state.RemindUtc[target.Id]=time.Value.ToUniversalTime();
                else state.RemindUtc.Remove(target.Id);
            })) return;
            if (reminder!=null && reminder.Id==target.Id) CloseReminder();
            UpdateInbox();
            if (storeError!=null) return;
            if (reply==null) Notify(time.HasValue ? "将在 "+When(time.Value.ToLocalTime())+" 提醒你" : "提醒已移除");
            else UI<Border>("Toast").Visibility=Visibility.Collapsed;
        }
        void UpdateInbox(bool render=true)
        {
            var now=DateTime.UtcNow;
            int priorUnread=unread;
            unread=catalog.Count(NewResult);
            int previous=due;
            due=inbox.RemindUtc.Values.Count(t=>t<=now);
            if (due>previous) {
                if (!IsVisible) showTrayNotice("Orbit 会话提醒",unread>0 ? "有会话到提醒时间了，点击查看待办。" : "有会话到提醒时间了，打开“稍后”查看。");
                else if (!compact && (reply==null || !UI<Border>("ReadBar").IsVisible || due>1 || DueTime(reply)==DateTime.MaxValue))
                    Notify("有会话到提醒时间了，点“稍后”查看");
            }
            alarm.Stop();
            var next=inbox.RemindUtc.Values.Where(t=>t>now).OrderBy(t=>t).FirstOrDefault();
            if (next!=default(DateTime)) {
                alarm.Interval=TimeSpan.FromMilliseconds(Math.Max(100,Math.Min(60000,(next-now).TotalMilliseconds)));
                alarm.Start();
            }
            UI<System.Windows.Shapes.Ellipse>("UnreadDot").Visibility=ShowIf(unread+due>0);
            Txt("SmallCount").Text=due>0 ? due+" 条提醒到期" : unread>0 ? unread+" 条新结果" : Txt("Count").Text+" 个 AI 窗口";
            Txt("SmallCount").Foreground=due>0 ? Ink("#FFCE8E") : unread>0 ? Ink("#93EBFF") : Ink("#F2F7FF");
            bool both=due>0 && unread>0;
            Txt("SmallAlso").Visibility=ShowIf(both);
            Txt("SmallAlso").Text=both ? unread+" 条新结果" : "";
            UI<StackPanel>("SmallMeter").Visibility=ShowIf(!both);
            AutomationProperties.SetName(Btn("Pill"),"展开 Orbit，"+Txt("SmallCount").Text+(both ? "，"+Txt("SmallAlso").Text : ""));
            DrawPulse(next);
            if (due>previous || unread>priorUnread) Greet(compact ? "MiniCompanion" : "Companion");
            DrawTray();
            QueueResults();
            DrawWeek();
            if (reply!=null) { LoadTitles(); RefreshNextReply(); RefreshReplyActions(); }
            if ((render || unread!=priorUnread) && page==1 && reply==null && !compact && SearchIncludes("SearchSessions")) Filter(true);
            if ((render || due!=previous || unread!=priorUnread) && page==3 && reply==null && !compact) RenderSessions();
        }

        void DrawPulse(DateTime next)
        {
            string title,detail;
            if (due+unread>0) {
                title=catalog.Count(IsPending)+" 个会话待处理";
                detail=due>0 && unread>0 ? due+" 条到期  ·  "+unread+" 条未读" : due>0 ? "查看到期提醒" : "查看未读结果";
            } else if (next!=default(DateTime)) {
                title=When(next.ToLocalTime())+" 提醒你";
                detail="管理稍后提醒";
            } else if (catalog.Any(s=>s.Updated!=DateTime.MinValue)) {
                title="暂无待办";
                detail="回顾最近的会话";
            } else {
                title="从一句提示词开始";
                detail="浏览常用语";
            }
            Txt("PulseTitle").Text=title;
            Txt("PulseDetail").Text=detail;
            AutomationProperties.SetName(Btn("PulseAction"),title+"，"+detail);
        }

        void RebuildCatalog()
        {
            var ids=new HashSet<string>();
            catalog.Clear();
            var cutoff=DateTime.Today.AddDays(-6);
            foreach (var s in meter.Sessions.Concat(archive.Sessions).Where(s=>s.Updated>=cutoff)
                     .OrderByDescending(s=>s.Updated).ThenByDescending(s=>s.ActivityTime.HasValue)) {
                string key=String.IsNullOrEmpty(s.Id) ? "?"+s.Updated.Ticks+" "+s.Project : s.Id;
                if (ids.Add(key)) catalog.Add(s);
                if (catalog.Count==100) break;
            }
            foreach (var id in inbox.Stars.Keys.Concat(inbox.RemindUtc.Keys))
                if (ids.Add(id)) catalog.Add(new SessionItem {Id=id,Project="本地会话",State="仅保留会话入口"});
            // Retain newly seen rows as they move past the one-hour live window.
            archive.Sessions=catalog.Where(s=>s.Updated!=DateTime.MinValue).ToList();
        }
        async void ScanHistory(bool force=false)
        {
            if (closing) return;
            if (!force && DateTime.UtcNow-lastHistory<TimeSpan.FromMinutes(5)) return;
            if (scanning) { rescan|=force; return; }
            string home=inboxHome;
            scanning=true;
            try {
                var data=await Task.Run(()=>Meter.History());
                if (closing || home!=inboxHome) return;
                archive=data;
                lastHistory=DateTime.UtcNow;
                RebuildCatalog();
            } finally {
                scanning=false;
                if (!closing) {
                    UpdateInbox();
                    if (rescan || home!=inboxHome) { rescan=false; ScanHistory(true); }
                }
            }
        }
        async void LoadTitles()
        {
            if (loadingTitles || catalog.Count==0 || compact || closing) return;
            string home=inboxHome;
            if (home==null) return;
            var index=new FileInfo(Path.Combine(home,"session_index.jsonl"));
            string key=home+"|"+(index.Exists ? index.LastWriteTimeUtc.Ticks+"|"+index.Length : "-");
            key+="|"+String.Join(",",catalog.Select(s=>s.Id).OrderBy(id=>id));
            if (titleKey==key) return;
            loadingTitles=true;
            try {
                var data=await Task.Run(()=>TitleIndex.Read(home));
                if (home==inboxHome && !closing) {
                    titles=catalog.Select(s=>s.Id).Where(id=>id!=null && data.ContainsKey(id))
                        .Distinct().ToDictionary(id=>id,id=>data[id],StringComparer.OrdinalIgnoreCase);
                    titleKey=key;
                }
            } finally {
                loadingTitles=false;
                if (!closing && !compact && home==inboxHome) {
                    if (reply!=null) RefreshNextReply();
                    else if (page==3) RenderSessions();
                    else if (page==1 && SearchIncludes("SearchSessions")) Filter(true);
                }
            }
        }
    }
}
