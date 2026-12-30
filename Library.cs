using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Orbit
{
    sealed partial class Assistant
    {
        readonly Snippet[] examples={
            new Snippet { Title="整理项目交接",Text="给下一位接手的人写一份交接说明。先用一句话说清目标和当前状态，再列出已完成的工作、验证证据和未解决的问题。把下一步写成可以直接执行的动作，并注明怎样判断完成。" },
            new Snippet { Title="复核结论与证据",Text="检查下面的结论。分开列出已验证事实、推断和缺失信息，指出最可能改变结论的反例。最后给出一个成本最低、能区分不同解释的验证方法。" },
            new Snippet { Title="排查报错",Text="根据下面的报错和操作过程，先定位最早的异常，再按可能性列出原因。给出能排除每个原因的只读检查、最小修复方案和复测步骤。证据不足时请明确指出。" },
            new Snippet { Title="提炼会议待办",Text="把下面的会议记录整理成决定和待办。每条待办列出负责人、截止时间、交付物和依赖，原文未说明的地方标为待确认。最后单列仍有分歧的问题。" },
            new Snippet { Title="精简中文表达",Text="将下面的内容改写为简洁、自然的中文。先给结果和影响，再写必要依据。保留原有数据、时间、约束与不确定性，删除重复和空泛的表述。只输出改写后的正文。" }
        };
        List<Snippet> saved=new List<Snippet>();
        SnippetStore store;
        Snippet draft;
        SessionItem reply;
        sealed class Reading {
            public SessionItem Item;
            public double Offset;
        }
        readonly List<Reading> trail=new List<Reading>();
        int trailIndex;
        bool reading;
        string pending;
        bool editing, loadedText;
        readonly List<int> matches=new List<int>();
        int currentMatch;
        TextBox Box(string id) { return UI<TextBox>(id); }
        bool Dirty { get { return editing && (draft.Title!=Box("TextTitle").Text || draft.Text!=Box("TextContent").Text); } }

        void WireText()
        {
            Btn("NewText").Click+=delegate { EditText(null); };
            Btn("ReloadText").Click+=delegate { loadedText=false; RenderLibrary(); };
            Btn("CopyDraft").Click+=delegate { CopyText(Box("TextContent").Text); };
            Btn("SaveText").Click+=delegate { Commit(false); };
            Btn("DeleteText").Click+=delegate { if (Confirm("delete")) Commit(true); };
            Btn("TextBack").Click+=delegate { LeaveEditor(); };
            Btn("Discard").Click+=delegate { LeaveEditor(); };
            Box("TextTitle").TextChanged+=delegate { EditorStatus(); };
            Box("TextContent").TextChanged+=delegate { EditorStatus(); };
            Btn("ReplyVisit").Click+=delegate { if (reply!=null) Visit(reply); };
            Btn("ReplyNext").Click+=delegate { OpenUnread(); };
            Btn("ReplyPrev").Click+=delegate { MoveReply(-1); };
            Btn("ReplyForward").Click+=delegate { MoveReply(1); };
            Btn("ReplyBack").Click+=delegate { CloseReply(true); };
            Btn("ReplyStar").Click+=delegate { ToggleStar(reply,Txt("ReplyName").Text); };
            Btn("ReplyRemind").Click+=delegate { ShowReminder(reply); };
            Btn("ReplyDone").Click+=delegate { CompleteReminder(reply); };
            var body=Box("ReplyText");
            body.SelectionChanged+=delegate { SelectionActions(); DrawMatch(); };
            body.AddHandler(ScrollViewer.ScrollChangedEvent,new ScrollChangedEventHandler((sender,e)=>{
                double distance=e.ExtentHeight-e.ViewportHeight;
                UI<Border>("ReadProgress").RenderTransform=new ScaleTransform(distance<=0 ? 0 : Math.Min(1,e.VerticalOffset/distance),1);
                DrawMatch();
            }));
            Btn("ReplyFind").Click+=delegate { StartFind(); };
            Btn("EndFind").Click+=delegate { EndFind(); body.Focus(); };
            Btn("FindBefore").Click+=delegate { ShowMatch(-1); Box("ReplyQuery").Focus(); };
            Btn("FindAfter").Click+=delegate { ShowMatch(1); Box("ReplyQuery").Focus(); };
            Box("ReplyQuery").TextChanged+=delegate { FindInReply(); };
            Btn("ReplySize").Click+=delegate {
                bool large=body.FontSize<17;
                int start=body.GetCharacterIndexFromPoint(new Point(6,4),true);
                body.FontSize=large ? 18 : 14;
                TextBlock.SetLineHeight(body,large ? 31 : 24);
                Txt("SizeLabel").Text=large ? "标准" : "大字";
                AutomationProperties.SetName(Btn("ReplySize"),large ? "恢复标准字号" : "切换大字阅读");
                body.UpdateLayout();
                if (start>=0) {
                    var anchor=body.GetRectFromCharacterIndex(start);
                    if (!anchor.IsEmpty) body.ScrollToVerticalOffset(body.VerticalOffset+anchor.Top);
                }
            };
            Btn("ReplyCopy").Click+=delegate { CopyText(body.SelectionLength>0 ? body.SelectedText : body.Text); };
            Btn("ReplySave").Click+=delegate {
                string content=body.SelectionLength>0 ? body.SelectedText : body.Text;
                if (content.Length>16000) { Notify("常用语最多 16000 个字符，请缩小选区"); return; }
                string title=Txt("ReplyName").Text;
                if (title.Length>48) title=title.Substring(0,Char.IsHighSurrogate(title[47]) ? 47 : 48);
                EditText(new Snippet {Title=title,Text=content});
            };
        }
        void SelectionActions()
        {
            if (reply==null || !Btn("ReplyCopy").IsVisible) return;
            var body=Box("ReplyText");
            bool selected=body.SelectionLength>0;
            int length=selected ? body.SelectionLength : body.Text.Length;
            Txt("ReadInfo").Text="·   "+(length>16000 ? (selected ? "最多摘录 16000 个字符" : "选取片段可存为常用语") : (selected ? "已选 " : "共 ")+length+" 个字符");
            Btn("ReplyCopy").Content=selected ? "复制所选" : "复制全文";
            Btn("ReplySave").Content=selected ? "摘录选段" : "存为常用语";
            bool miss=!selected && Box("ReplyQuery").Text.Length>0 && matches.Count==0;
            Btn("ReplyCopy").IsEnabled=Btn("ReplySave").IsEnabled=!miss;
            Btn("ReplySave").Visibility=ShowIf(length<=16000);
        }
        void StartFind()
        {
            CloseReminder();
            var body=Box("ReplyText");
            var input=Box("ReplyQuery");
            UI<Border>("ReadBar").Visibility=Visibility.Collapsed;
            UI<Border>("FindBar").Visibility=Visibility.Visible;
            if (body.SelectionLength>0 && body.SelectionLength<=input.MaxLength && body.SelectedText.IndexOfAny(new[]{'\r','\n'})<0)
                input.Text=body.SelectedText;
            input.Focus(); input.SelectAll();
        }
        void EndFind()
        {
            Box("ReplyQuery").Clear();
            UI<Border>("FindBar").Visibility=Visibility.Collapsed;
            UI<Border>("ReadBar").Visibility=Visibility.Visible;
        }
        bool ReaderKey(Key key,ModifierKeys modifiers)
        {
            if (reminder!=null) return false;
            if (modifiers==ModifierKeys.Alt && (key==Key.Left || key==Key.Right))
                return MoveReply(key==Key.Left ? -1 : 1);
            if (!UI<Grid>("ReadTools").IsVisible) return false;
            bool finding=UI<Border>("FindBar").IsVisible;
            if (key==Key.F && modifiers==ModifierKeys.Control) { StartFind(); return true; }
            if (key==Key.Escape && finding) { EndFind(); Box("ReplyText").Focus(); return true; }
            if (modifiers!=ModifierKeys.None && modifiers!=ModifierKeys.Shift) return false;
            if (key!=Key.F3 && !(key==Key.Enter && Box("ReplyQuery").IsKeyboardFocused)) return false;
            if (finding) ShowMatch(modifiers==ModifierKeys.Shift ? -1 : 1);
            else StartFind();
            return true;
        }
        void FindInReply()
        {
            var body=Box("ReplyText");
            string term=Box("ReplyQuery").Text, text=body.Text;
            matches.Clear();
            currentMatch=0;
            if (term.Length>0)
                for (int pos=0;(pos=text.IndexOf(term,pos,StringComparison.OrdinalIgnoreCase))>=0;pos+=term.Length)
                    matches.Add(pos);
            Txt("FindHint").Visibility=ShowIf(term.Length==0);
            Btn("FindBefore").IsEnabled=Btn("FindAfter").IsEnabled=matches.Count>1;
            if (matches.Count>0) ShowMatch(0);
            else {
                body.SelectionLength=0;
                SelectionActions();
                DrawMatch();
                Txt("FindCount").Text=term.Length==0 ? "" : "无匹配";
            }
        }
        void ShowMatch(int delta)
        {
            if (matches.Count==0) return;
            currentMatch=(currentMatch+delta+matches.Count)%matches.Count;
            var body=Box("ReplyText");
            int pos=matches[currentMatch];
            body.Select(pos,Box("ReplyQuery").Text.Length);
            // WPF line numbers use font metrics, not the custom line height of the reader.
            var rect=body.GetRectFromCharacterIndex(pos);
            var last=body.GetRectFromCharacterIndex(pos+body.SelectionLength-1,true);
            if (!rect.IsEmpty && (rect.Top<0 || last.Bottom>body.ViewportHeight))
                body.ScrollToVerticalOffset(body.VerticalOffset+rect.Top-body.ViewportHeight*.25);
            DrawMatch();
            Txt("FindCount").Text=(currentMatch+1)+" / "+matches.Count;
        }
        void DrawMatch()
        {
            var mark=UI<System.Windows.Shapes.Path>("FindMark");
            mark.Data=null;
            if (matches.Count==0) return;
            var body=Box("ReplyText");
            int start=matches[currentMatch], end=start+Box("ReplyQuery").Text.Length;
            if (body.SelectionStart!=start || body.SelectionLength!=end-start) return;
            // The search box keeps keyboard focus. Draw the hit underneath the unmodified text.
            var ranges=new GeometryGroup();
            var row=Rect.Empty;
            for (int i=start;i<=end;i++) {
                var cell=i==end ? Rect.Empty : body.GetRectFromCharacterIndex(i);
                if (!row.IsEmpty && (cell.IsEmpty || cell.Top!=row.Top)) {
                    row.Inflate(1,0);
                    ranges.Children.Add(new RectangleGeometry(row,3,3));
                    row=Rect.Empty;
                }
                if (cell.IsEmpty) continue;
                cell.Union(body.GetRectFromCharacterIndex(i,true));
                row.Union(cell);
            }
            mark.Data=ranges;
        }
        void LoadText()
        {
            if (loadedText) return;
            loadedText=true;
            try {
                if (positionFile==null) return;
                store=new SnippetStore(Path.Combine(Path.GetDirectoryName(positionFile),"snippets.dat"));
                saved=store.Load();
            } catch (InvalidOperationException e) {
                saved.Clear(); store=null; Notify(e.Message);
            }
        }
        void RenderLibrary()
        {
            LoadText();
            UI<Grid>("Composer").Visibility=ShowIf(editing);
            UI<Grid>("LibraryList").Visibility=ShowIf(!editing);
            if (editing) return;
            Txt("SavedCount").Text=store==null ? "本机常用语不可用" : saved.Count==0 ? "我的常用语" : "我的常用语   "+saved.Count;
            var rows=UI<StackPanel>("SnippetRows");
            rows.Children.Clear();
            foreach (var entry in saved) SnippetRow(rows,entry);
            var caption=TextLabel("内置提示词",13,"#A6BBD0");
            caption.Margin=new Thickness(7,12,0,8);
            rows.Children.Add(caption);
            foreach (var entry in examples) SnippetRow(rows,entry);
            UI<ScrollViewer>("LibraryScroll").ScrollToTop();
        }
        void SnippetRow(StackPanel rows,Snippet item,bool search=false)
        {
            bool own=item.Id!=null;
            var row=new Button { Height=56,Tag=item.Id,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(8,0,5,0) };
            if (search) {
                row.Tag="text:"+item.Id+":"+item.Title;
                row.ToolTip=item.Title;
                row.Padding=new Thickness(15,0,14,0);
            }
            var line=new DockPanel();
            var icon=Symbol(own ? "\uE840" : "\uE8A4");
            icon.Foreground=Ink(own ? "#8DDCFF" : "#89AAC9");
            icon.Margin=new Thickness(0,0,14,0);
            line.Children.Add(icon);
            var copy=new Button { Content="复制",Style=(Style)root.FindResource("Action"),Height=30,FontSize=12 };
            copy.Click+=(s,e)=>{ e.Handled=true; CopyText(item.Text); };
            AutomationProperties.SetName(copy,"复制 "+item.Title);
            DockPanel.SetDock(copy,Dock.Right); line.Children.Add(copy);
            var label=new StackPanel { VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,12,0) };
            var heading=TextLabel(item.Title,14,"#F2F6FC");
            heading.FontWeight=FontWeights.SemiBold;
            label.Children.Add(heading);
            var detail=TextLabel(own ? (search ? "常用语   ·   点击查看或编辑" : "点击查看或编辑") : item.Text,12,"#A9BCD3");
            detail.Margin=new Thickness(0,4,0,0);
            label.Children.Add(detail);
            line.Children.Add(label);
            row.Content=line;
            AutomationProperties.SetName(row,"编辑 "+item.Title);
            row.Click+=(s,e)=>{ if (e.OriginalSource==row) EditText(item); };
            rows.Children.Add(row);
        }
        void EditText(Snippet item)
        {
            if (Dirty) { Page(4); Notify("请先保存或取消当前编辑"); return; }
            draft=item ?? new Snippet {Title="",Text=""};
            editing=true;
            Page(4);
            Txt("EditorHeading").Text=item==null ? "新建常用语" : draft.Id==null ? "另存为常用语" : "编辑常用语";
            Btn("DeleteText").Visibility=ShowIf(draft.Id!=null);
            Box("TextTitle").Text=draft.Title;
            Box("TextContent").Text=draft.Text;
            Box("TextContent").ScrollToHome();
            EditorStatus();
            Box(item==null ? "TextTitle" : "TextContent").Focus();
        }
        void EditorStatus()
        {
            pending=null;
            Txt("TitleHint").Visibility=ShowIf(Box("TextTitle").Text.Length==0);
            int n=Box("TextContent").Text.Length;
            Txt("ContentHint").Visibility=ShowIf(n==0);
            Txt("EditorNote").Foreground=Ink("#A9BED6");
            Txt("EditorNote").Text=n+" / 16000"+(Dirty ? "    ·    未保存" : draft!=null && draft.Id!=null ? "    ·    已保存到本机" : "    ·    仅点保存后写入本机");
        }
        bool Confirm(string action)
        {
            if (pending==action) { pending=null; return true; }
            pending=action;
            Txt("EditorNote").Foreground=Ink("#FFC7AA");
            Txt("EditorNote").Text=action=="delete" ? "再次点击删除，确认移除此常用语" : "有未保存的修改，再次返回将放弃修改";
            return false;
        }
        void LeaveEditor()
        {
            if (Dirty && !Confirm("leave")) return;
            editing=false; draft=null;
            Box("TextTitle").Clear(); Box("TextContent").Clear();
            RenderLibrary();
        }
        void Commit(bool remove)
        {
            if (!editing || (remove && draft.Id==null)) return;
            if (store==null) { Notify("常用语暂不可用，请返回并刷新"); return; }
            var next=saved.Where(s=>s.Id!=draft.Id).ToList();
            if (!remove) next.Insert(0,new Snippet { Id=draft.Id ?? Guid.NewGuid().ToString("D"),Title=Box("TextTitle").Text.Trim(), Text=Box("TextContent").Text });
            try {
                store.Save(next);
                saved=next;
                editing=false; LeaveEditor();
                Notify(remove ? "已删除常用语" : "已保存到本机");
            } catch (InvalidOperationException e) { Notify(e.Message); }
        }

        bool ReadableUnread(SessionItem item)
        {
            return NewResult(item) && CanPreview(item) && item.Result.Digest!=null && ThreadLink(item.Id)!=null;
        }
        IEnumerable<SessionItem> ReadingQueue()
        {
            var items=page==1 ? MatchingSessions(SearchMatcher()) : VisibleItems();
            var visited=new HashSet<string>(trail.Select(p=>Receipt(p.Item)));
            return items.Where(s=>ReadableUnread(s) && !visited.Contains(Receipt(s)));
        }
        void OpenUnread()
        {
            if (reading) return;
            var next=ReadingQueue().FirstOrDefault();
            if (next!=null) PreviewReply(next,NameOf(next));
            else if (reply==null) RenderSessions();
            else RefreshNextReply();
        }
        bool MoveReply(int delta)
        {
            int index=trailIndex+delta;
            if (reading || index<0 || index>=trail.Count) return false;
            var item=trail[index].Item;
            PreviewReply(item,NameOf(item),index);
            return true;
        }
        void RefreshNextReply()
        {
            int remaining=reading ? 0 : ReadingQueue().Count();
            Btn("ReplyNext").Visibility=ShowIf(remaining>0);
            Btn("ReplyNext").Content="下一条未读  "+remaining;
            UI<StackPanel>("TrailBar").Visibility=ShowIf(trail.Count>1);
            Txt("TrailCount").Text=(trailIndex+1)+" / "+trail.Count;
            Btn("ReplyPrev").IsEnabled=!reading && trailIndex>0;
            Btn("ReplyForward").IsEnabled=!reading && trailIndex+1<trail.Count;
        }
        void RefreshReplyActions()
        {
            if (!Btn("ReplyCopy").IsVisible) return;
            bool starred=inbox.Stars.ContainsKey(reply.Id);
            Txt("StarGlyph").Text=starred ? "\uE735" : "\uE734";
            Txt("StarLabel").Text=starred ? "已收藏" : "收藏";
            var star=Btn("ReplyStar");
            star.Foreground=Ink(starred ? "#8FE4FF" : "#ECF5FF");
            star.ToolTip=starred ? "取消收藏" : "收藏会话";
            AutomationProperties.SetName(star,(string)star.ToolTip);

            DateTime utc;
            bool scheduled=inbox.RemindUtc.TryGetValue(reply.Id,out utc);
            bool ready=scheduled && utc<=DateTime.UtcNow;
            var clock=Btn("ReplyRemind");
            clock.Foreground=Ink(ready ? "#FFCF93" : scheduled ? "#8FE4FF" : "#ECF5FF");
            Txt("ReminderLabel").Text=ready ? "到期 · 推迟" : scheduled ? When(utc.ToLocalTime()) : "提醒";
            clock.ToolTip=scheduled ? (ready ? "推迟提醒" : "修改或取消提醒")+" · "+utc.ToLocalTime().ToString("M/d HH:mm") : "稍后提醒";
            AutomationProperties.SetName(clock,(string)clock.ToolTip);
            Btn("ReplyDone").Visibility=ShowIf(ready);
        }
        async void PreviewReply(SessionItem item,string title,int index=-1)
        {
            var box=Box("ReplyText");
            if (reply!=null && Btn("ReplyCopy").IsVisible) trail[trailIndex].Offset=box.VerticalOffset;
            if (index<0) {
                // Keep only the locator and scroll position. Revalidate the file on every visit.
                if (trail.Count==100) trail.RemoveAt(0);
                index=trail.Count;
                trail.Add(new Reading { Item=item });
            }
            trailIndex=index;
            var entry=trail[index];
            reading=true;
            CloseReminder();
            EndFind();
            reply=item;
            UI<Border>("Toast").Visibility=Visibility.Collapsed;
            UI<Grid>("SearchPanel").Visibility=Visibility.Collapsed;
            UI<Grid>("SessionPanel").Visibility=Visibility.Collapsed;
            UI<Grid>("ReplyPanel").Visibility=Visibility.Visible;
            var back=Btn("ReplyBack");
            string destination=page==1 ? "返回搜索" : "返回会话";
            back.ToolTip=destination+"  Esc";
            AutomationProperties.SetName(back,destination);
            back.Focus();
            Txt("ReplyName").Text=title;
            Txt("ReplyName").ToolTip=title;
            Txt("ReplyStamp").Text=When(item.Completed.Value)+" 完成";
            Txt("ReadInfo").Text="";
            UI<Grid>("ReadTools").Visibility=Visibility.Collapsed;
            Btn("ReplyNext").Visibility=Btn("ReplySave").Visibility=Btn("ReplyCopy").Visibility=Visibility.Collapsed;
            RefreshNextReply();
            box.Text="正在读取本轮结果…";
            try {
                string text=await Task.Run(()=>ResultReader.Read(item));
                if (reply!=item || closing || trail[trailIndex]!=entry) return;
                reading=false;
                box.Text=text;
                UI<Grid>("ReadTools").Visibility=Visibility.Visible;
                Btn("ReplyCopy").Visibility=Visibility.Visible;
                SelectionActions();
                if (NewResult(item)) Acknowledge(new[]{item});
                UpdateInbox(false);
                box.UpdateLayout();
                box.ScrollToVerticalOffset(entry.Offset);
            } catch (InvalidOperationException ex) {
                if (reply!=item || closing || trail[trailIndex]!=entry) return;
                reading=false;
                box.Text=ex.Message;
                RefreshNextReply();
            }
        }
        void CloseReply(bool back=false)
        {
            if (reply==null) return;
            string id=reply.Id;
            CloseReminder();
            reply=null;
            reading=false;
            trail.Clear();
            trailIndex=0;
            UI<StackPanel>("TrailBar").Visibility=Visibility.Collapsed;
            EndFind();
            UI<Grid>("ReadTools").Visibility=Visibility.Collapsed;
            Txt("ReadInfo").Text="";
            Txt("ReminderLabel").Text="";
            Btn("ReplyRemind").ToolTip=null;
            AutomationProperties.SetName(Btn("ReplyRemind"),"");
            Box("ReplyText").Clear();
            Txt("ReplyName").Text="";
            Txt("ReplyStamp").Text="";
            Txt("ReplyName").ToolTip=null;
            UI<Grid>("ReplyPanel").Visibility=Visibility.Collapsed;
            if (page==3) { UI<Grid>("SessionPanel").Visibility=Visibility.Visible; RenderSessions(); }
            if (page==1 && back) {
                UI<Grid>("SearchPanel").Visibility=Visibility.Visible;
                Filter(true,id);
                query.Focus();
            }
        }
    }
}
