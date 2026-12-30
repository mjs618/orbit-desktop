using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Orbit
{
    sealed partial class Assistant
    {
        static string ThreadLink(string id)
        {
            Guid guid;
            if (!Guid.TryParseExact(id,"D",out guid) || guid==Guid.Empty) return null;
            return "codex://threads/"+guid.ToString("D");
        }
        void Visit(SessionItem session)
        {
            var uri=ThreadLink(session.Id);
            if (uri==null) { Notify("缺少有效的会话编号"); return; }
            try {
                using (Process.Start(new ProcessStartInfo(uri) { UseShellExecute=true })) {}
                Acknowledge(new[]{session});
                UpdateInbox();
                if (!pinned) Fold();
            }
            catch (System.ComponentModel.Win32Exception) { Notify("未能打开会话，请检查 Codex 客户端"); }
            catch (InvalidOperationException) { Notify("未能启动 Codex"); }
        }
        static string When(DateTime local)
        {
            if (local==DateTime.MinValue) return "";
            if (local.Date==DateTime.Today) return local.ToString("HH:mm");
            if (local.Date==DateTime.Today.AddDays(-1)) return "昨天 "+local.ToString("HH:mm");
            if (local.Date==DateTime.Today.AddDays(1)) return "明天 "+local.ToString("HH:mm");
            return local.ToString("M/d HH:mm");
        }
        string NameOf(SessionItem item)
        {
            string name;
            if (titles.TryGetValue(item.Id ?? "",out name) || inbox.Stars.TryGetValue(item.Id ?? "",out name)) return name;
            if (item.Project=="本地会话" && !String.IsNullOrEmpty(item.Id)) return "会话 "+item.Id.Substring(item.Id.Length-6);
            return item.Project;
        }
        void ResetList()
        {
            showCount=16;
            RenderSessions();
            UI<ScrollViewer>("SessionScroll").ScrollToTop();
        }
        void ChooseScope(int index)
        {
            CloseReminder();
            scope=index;
            dayFilter=null;
            ResetList();
        }
        DateTime DueTime(SessionItem s)
        {
            DateTime at;
            return inbox.RemindUtc.TryGetValue(s.Id ?? "",out at) && at<=DateTime.UtcNow ? at : DateTime.MaxValue;
        }
        bool IsPending(SessionItem s) { return NewResult(s) || DueTime(s)!=DateTime.MaxValue; }
        IEnumerable<SessionItem> VisibleItems()
        {
            var words=Box("SessionQuery").Text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            var hits=catalog.Where(s=>words.All(t=>(NameOf(s)+" "+s.Project).IndexOf(t,StringComparison.OrdinalIgnoreCase)>=0));
            if (dayFilter.HasValue) hits=hits.Where(s=>s.Updated.Date==dayFilter.Value);
            if (scope==4) return hits.Where(IsPending).OrderBy(DueTime);
            if (scope==3) return hits.Where(s=>inbox.RemindUtc.ContainsKey(s.Id)).OrderBy(s=>inbox.RemindUtc[s.Id]);
            if (scope==2) return hits.Where(s=>inbox.Stars.ContainsKey(s.Id)).OrderByDescending(NewResult);
            if (scope==1) return hits.Where(NewResult);
            return hits.Where(s=>s.Updated!=DateTime.MinValue).OrderByDescending(NewResult);
        }
        void RenderSessions()
        {
            LoadTitles();
            var pane=UI<StackPanel>("SessionRows");
            var focus=KeyboardFocusId(pane);
            pane.Children.Clear();
            string[] labels={"最近","未读","收藏","稍后","待办"};
            int[] counts={catalog.Count(s=>s.Updated!=DateTime.MinValue),unread,inbox.Stars.Count,inbox.RemindUtc.Count,catalog.Count(IsPending)};
            for(int i=0;i<filters.Length;i++) {
                var tab=filters[i];
                tab.Content=labels[i]+"  "+counts[i];
                tab.Background=i==scope ? Ink("#213D55") : Brushes.Transparent;
                tab.Foreground=Ink(i==scope || (i==3 && due>0) ? "#94E1FF" : "#B3C6DA");
                tab.FontWeight=i==scope ? FontWeights.SemiBold : FontWeights.Normal;
            }
            bool search=Box("SessionQuery").Text.Length>0;
            Btn("DayChip").Visibility=ShowIf(dayFilter.HasValue);
            if (dayFilter.HasValue) Btn("DayChip").Content=dayFilter.Value.ToString("M/d")+"   ×";
            Btn("ClearSessions").Visibility=ShowIf(search);
            Txt("SessionHint").Visibility=ShowIf(!search);
            var items=VisibleItems().ToList();
            int count=items.Count(NewResult);
            int queue=items.Count(ReadableUnread);
            UI<DockPanel>("QueueBar").Visibility=ShowIf(count>0);
            Btn("StartReading").Visibility=ShowIf(queue>0);
            Txt("QueueCount").Text=queue.ToString();
            AutomationProperties.SetName(Btn("StartReading"),"连续阅读 "+queue+" 条未读回复");
            PruneReadMarks();
            Btn("UndoSeen").Visibility=ShowIf(undoSeen.Count>0);
            Btn("UndoSeen").Content="撤销已读  "+undoSeen.Count;
            Btn("Seen").Visibility=ShowIf(count>0);
            Btn("Seen").Content="标为已读  "+count;
            Btn("Seen").ToolTip="标记当前筛选下的所有未读结果";
            var foot=Txt("Scope");
            foot.Text=storeError!=null ? "状态未保存 · 仅本次有效" : storeStale ? "保存未完成，请刷新重试" : scanning ? "正在读取近期会话…" :
                search || dayFilter.HasValue ? "找到 "+items.Count+" 条会话" : scope==2 ? "收藏会保留会话入口" :
                scope==4 ? (items.Count==0 ? "已处理完" : due+" 条到期 · "+unread+" 条未读") :
                scope==3 ? (due>0 ? "有 "+due+" 条提醒到期" : "到时胶囊会提示你") :
                "近 7 天  ·  Codex"+(archive.HistoryPartial ? "  ·  部分记录" : "");
            foot.ToolTip=storeError ?? "最近七个日期目录，最多 100 个主会话。仅在预览时解码回复。";
            bool cleared=items.Count==0 && !search && !scanning && (scope==1 || scope==4);
            UI<StackPanel>("ClearSky").Visibility=ShowIf(cleared);
            if (cleared) {
                Txt("ClearTitle").Text=scope==4 ? "暂无待办" : "没有未读结果";
                return;
            }
            if (items.Count==0) {
                string[] blanks={"近 7 天没有会话","没有未读结果","点会话左侧的星标即可收藏","点会话右侧的时钟设置提醒","没有未读结果或到期提醒"};
                var empty=TextLabel(scanning ? "正在读取本机会话…" : search ? "没有匹配的会话" :
                    scope==0 && archive.HistoryPartial ? "暂时没有可用的记录" : blanks[scope],14,"#A9BBD1");
                empty.Margin=new Thickness(0,72,0,0);
                empty.HorizontalAlignment=HorizontalAlignment.Center;
                pane.Children.Add(empty);
                return;
            }
            foreach(var item in items.Take(showCount)) AddSession(pane,item,focus);
            if (items.Count>showCount) {
                var more=new Button { Content="继续显示  ·  还有 "+(items.Count-showCount)+" 条",Height=38,Foreground=Ink("#9AD9FF") };
                more.Click+=delegate { showCount+=16; RenderSessions(); };
                pane.Children.Add(more);
            }
        }
        static bool CanPreview(SessionItem item) { return item.State=="本轮结束" && item.Result!=null; }
        Button AddPreview(DockPanel line,SessionItem item,string name,bool highlight)
        {
            var preview=SessionAction(line,"预览",name,"预览",()=>PreviewReply(item,name));
            if (highlight) { preview.Background=Ink("#98E1FF"); preview.Foreground=Ink("#11273D"); }
            return preview;
        }
        Button SessionAction(DockPanel line,string caption,string title,string hint,Action action,bool symbol=false,bool left=false)
        {
            var b=new Button { Content=caption,ToolTip=hint,Height=30,Margin=new Thickness(left ? 0 : 4,0,left ? 6 : 0,0) };
            if (symbol) b.Style=(Style)root.FindResource("Symbol");
            else {
                b.FontSize=12; b.Padding=new Thickness(7,0,7,0); b.Foreground=Ink("#B6E6FF"); b.Background=Ink("#254663");
            }
            AutomationProperties.SetName(b,hint+" "+title);
            b.Click+=(sender,e)=>{ e.Handled=true; action(); };
            DockPanel.SetDock(b,left ? Dock.Left : Dock.Right);
            line.Children.Add(b);
            return b;
        }
        void AddSession(StackPanel pane,SessionItem s,string focus)
        {
            bool fresh=NewResult(s),valid=ThreadLink(s.Id)!=null,starred=valid && inbox.Stars.ContainsKey(s.Id);
            DateTime utc=default(DateTime);
            bool scheduled=valid && inbox.RemindUtc.TryGetValue(s.Id,out utc);
            bool ready=scheduled && utc<=DateTime.UtcNow;
            var name=NameOf(s);
            var row=new Button { Tag=s.Id,Height=63,HorizontalContentAlignment=HorizontalAlignment.Stretch,
                Padding=new Thickness(4,0,5,0),IsEnabled=valid,ToolTip=valid ? "在 Codex 打开此会话" : "此记录缺少有效会话编号",
                Background=ready ? Ink("#36323A") : fresh ? Ink("#1B374F") : Brushes.Transparent,Margin=new Thickness(0,0,0,2) };
            ToolTipService.SetShowOnDisabled(row,true);
            AutomationProperties.SetName(row,name+"，"+(ready ? "提醒到期，" : "")+(fresh ? "新结果" : s.State));
            var line=new DockPanel();
            if (valid) {
                var star=SessionAction(line,starred ? "\uE735" : "\uE734",name,starred ? "取消收藏" : "收藏",()=>ToggleStar(s,name),true,true);
                star.Foreground=Ink(starred ? "#85DDFF" : "#8CA6C1");
                if (ready) {
                    var done=SessionAction(line,"完成",name,"完成提醒",()=>CompleteReminder(s));
                    done.Background=Ink("#FFCF93"); done.Foreground=Ink("#302337");
                    SessionAction(line,"推迟",name,"推迟提醒",()=>ShowReminder(s)).Background=Brushes.Transparent;
                }
                else {
                    var clock=SessionAction(line,"\uE823",name,scheduled ? "修改提醒" : "稍后提醒",()=>ShowReminder(s),true);
                    clock.Foreground=Ink(scheduled ? "#89DFFF" : "#9BACBE");
                }
                if (fresh && !ready) SessionAction(line,"标已读",name,"标为已读",()=>MarkSeen(new[]{s})).Background=Brushes.Transparent;
                if (CanPreview(s)) AddPreview(line,s,name,false);
            }
            var label=new StackPanel { VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(valid ? 0 : 38,0,6,0) };
            var heading=TextLabel(name,14,"#F0F6FF");
            heading.FontWeight=FontWeights.SemiBold; heading.ToolTip=name; label.Children.Add(heading);
            var when=When(s.State=="近期更新" ? s.Updated : s.ActivityTime ?? s.Updated);
            string info=scheduled ? (ready ? "提醒到期" : "提醒")+"  ·  "+When(utc.ToLocalTime()) : !valid ? "无法跳转" : fresh ? "新结果" : s.State;
            if (!scheduled && when!="") info+="  ·  "+when;
            if (scheduled && fresh) info+="  ·  新结果";
            if (!scheduled && s.State=="本轮结束" && s.Started<=s.Completed) {
                var time=s.Completed.Value-s.Started.Value;
                info+="  ·  "+(time.TotalMinutes<1 ? Math.Max(1,(int)time.TotalSeconds)+" 秒" : time.TotalHours<1 ?
                    (int)time.TotalMinutes+" 分 "+time.Seconds+" 秒" : (int)time.TotalHours+" 小时 "+time.Minutes+" 分");
            }
            if (s.Project!=name && s.Project!="本地会话") info+="  ·  "+s.Project;
            if (s.Project==name && valid) info+="  ·  "+s.Id.Substring(s.Id.Length-6);
            var sub=TextLabel(info,12,ready ? "#FFCF93" : fresh || scheduled ? "#92DCFF" : "#A3B9D1");
            sub.ToolTip=info; sub.Margin=new Thickness(0,4,0,0);
            label.Children.Add(sub); line.Children.Add(label);
            row.Content=line;
            row.Click+=(sender,e)=>{ if (e.OriginalSource==row) Visit(s); };
            pane.Children.Add(row);
            if (!String.IsNullOrEmpty(focus) && focus==s.Id) row.Focus();
        }
        static string KeyboardFocusId(StackPanel pane)
        {
            var current=pane.Children.OfType<Button>().FirstOrDefault(b=>b.IsKeyboardFocusWithin);
            return current==null ? null : current.Tag as string;
        }
    }
}
