using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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
        string pending;
        bool editing, loadedText;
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
            Btn("ReplyNext").Click+=delegate {
                var next=NextUnreadReply();
                if (next!=null) PreviewReply(next,NameOf(next));
                else RefreshNextReply();
            };
            Btn("ReplyBack").Click+=delegate { CloseReply(); };
            Btn("ReplyCopy").Click+=delegate { CopyText(Box("ReplyText").Text); };
            Btn("ReplySave").Click+=delegate {
                string content=Box("ReplyText").Text;
                if (content.Length>16000) { Notify("回复超过 16000 字，请选取需要的部分复制"); return; }
                string title=Txt("ReplyName").Text;
                if (title.Length>48) title=title.Substring(0,Char.IsHighSurrogate(title[47]) ? 47 : 48);
                EditText(new Snippet {Title=title,Text=content});
            };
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
        void SnippetRow(StackPanel rows,Snippet item)
        {
            bool own=item.Id!=null;
            var row=new Button { Height=56,Tag=item.Id,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(8,0,5,0) };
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
            var detail=TextLabel(own ? "点击查看或编辑" : item.Text,12,"#A9BCD3");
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

        SessionItem NextUnreadReply()
        {
            if (reply==null || !Btn("ReplyCopy").IsVisible) return null;
            return VisibleItems().FirstOrDefault(s=>NewResult(s) && s.Result!=null &&
                s.Result.Digest!=null && Receipt(s)!=Receipt(reply));
        }
        void RefreshNextReply()
        {
            Btn("ReplyNext").Visibility=ShowIf(NextUnreadReply()!=null);
        }
        async void PreviewReply(SessionItem item,string title)
        {
            reply=item;
            UI<Grid>("SessionPanel").Visibility=Visibility.Collapsed;
            UI<Grid>("ReplyPanel").Visibility=Visibility.Visible;
            Txt("ReplyName").Text=title;
            Txt("ReplyName").ToolTip=title;
            Txt("ReplyStamp").Text="Codex   ·   "+item.Completed.Value.ToString("M 月 d 日  HH:mm")+" 完成";
            var box=Box("ReplyText");
            box.Text="正在读取本轮结果…";
            Btn("ReplyNext").Visibility=Btn("ReplySave").Visibility=Btn("ReplyCopy").Visibility=Visibility.Collapsed;
            try {
                string text=await Task.Run(()=>ResultReader.Read(item));
                if (reply!=item || closing) return;
                box.Text=text;
                box.ScrollToHome();
                Btn("ReplySave").Visibility=ShowIf(text.Length<=16000);
                Btn("ReplyCopy").Visibility=Visibility.Visible;
                Acknowledge(new[]{item}); UpdateInbox(false);
            } catch (InvalidOperationException ex) {
                if (reply==item && !closing) box.Text=ex.Message;
            }
        }
        void CloseReply()
        {
            if (reply==null) return;
            reply=null;
            Box("ReplyText").Clear();
            Txt("ReplyName").Text="";
            Txt("ReplyName").ToolTip=null;
            UI<Grid>("ReplyPanel").Visibility=Visibility.Collapsed;
            if (page==3) { UI<Grid>("SessionPanel").Visibility=Visibility.Visible; RenderSessions(); }
        }
    }
}
