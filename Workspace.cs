using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Orbit
{
    sealed partial class Assistant
    {
        bool pairing;
        WinItem leftWindow;
        Action<DataObject> writeClipboard=data=>Clipboard.SetDataObject(data,true);
        void WireWorkspace()
        {
            Btn("QuickPair").Click+=delegate { Page(1); SetPairMode(true); };
            Btn("TogglePair").Click+=delegate { SetPairMode(!pairing); };
            Btn("AllFiles").Click+=delegate { CopyBatch(false); };
            Btn("AllPaths").Click+=delegate { CopyBatch(true); };
            AttachTransfer(Btn("AllFiles"),null);
        }

        void SetPairMode(bool on)
        {
            pairing=on;
            leftWindow=null;
            UI<Grid>("PairBar").Visibility=ShowIf(on);
            Btn("TogglePair").Content=on ? "取消并排" : "双窗并排";
            Txt("LeftSlot").Text="选择左侧窗口";
            Txt("LeftSlot").ToolTip=null;
            Txt("RightSlot").Text="选择右侧窗口";
            UI<Border>("RightSlotBox").Background=Ink("#1B2A3B");
            UI<System.Windows.Controls.Primitives.UniformGrid>("SearchKinds").Visibility=ShowIf(!on);
            if (on) query.Clear();
            if (page==1 && !compact) { Filter(); query.Focus(); }
        }
        async void ChoosePair(WinItem item)
        {
            if (leftWindow==null) {
                leftWindow=item;
                Txt("LeftSlot").Text="左侧   ·   "+item.App;
                Txt("LeftSlot").ToolTip=item.Title;
                UI<Border>("RightSlotBox").Background=Ink("#225579");
                Txt("RightSlot").Text="请选择右侧窗口";
                query.Clear();
                Filter(); query.Focus();
                return;
            }
            var left=leftWindow;
            string error=await Placement.Pair(left,item);
            if (closing) return;
            if (leftWindow==left) {
                SetPairMode(false);
                query.Clear();
                if (error==null) Notify("已并排显示，可撤销本次布局");
            }
            AfterMove(error);
        }
        void CopyText(string text)
        {
            if (String.IsNullOrWhiteSpace(text)) { Notify("没有可复制的内容"); return; }
            Copy(new DataObject(DataFormats.UnicodeText,text),"已复制文字");
        }
        void Copy(DataObject data,string message)
        {
            try { writeClipboard(data); Notify(message); }
            catch (System.Runtime.InteropServices.ExternalException) { Notify("剪贴板被占用，请稍后重试"); }
            catch (InvalidOperationException) { Notify("复制失败，请重试"); }
        }
        bool Available(string[] paths)
        {
            if (paths.Length==0) return false;
            if (paths.All(File.Exists)) return true;
            Notify(paths.Length==1 ? "原文件已移走或当前不可用" : "有文件已移走，请先移除失效项");
            return false;
        }
        bool FileKey(Key key,ModifierKeys modifiers)
        {
            if (modifiers==ModifierKeys.Control) {
                if (key==Key.V) Paste();
                else if (key==Key.A && files.Count>0) SelectFiles(true);
                else if (key==Key.C) CopyBatch(false);
                else return false;
            } else if (key==Key.C && modifiers==(ModifierKeys.Control|ModifierKeys.Shift)) CopyBatch(true);
            else return false;
            return true;
        }
        string[] BatchPaths()
        {
            return picked==null ? files.ToArray() : files.Where(picked.Contains).ToArray();
        }
        void CopyBatch(bool pathsOnly,string file=null)
        {
            var paths=file==null ? BatchPaths() : new[]{file};
            if (paths.Length==0) { Notify("请先勾选文件"); return; }
            if (!Available(paths)) return;
            if (pathsOnly) CopyText(String.Join(Environment.NewLine,paths));
            else Copy(new DataObject(DataFormats.FileDrop,paths),"已复制 "+paths.Length+" 个文件");
        }

        void AttachTransfer(FrameworkElement drag,string file)
        {
            Point? down=null;
            drag.PreviewMouseLeftButtonDown+=(s,e)=>{
                down=e.GetPosition(this);
                if (!(drag is Button)) drag.CaptureMouse();
            };
            drag.PreviewMouseLeftButtonUp+=delegate { down=null; if (!(drag is Button)) drag.ReleaseMouseCapture(); };
            drag.LostMouseCapture+=delegate { down=null; };
            drag.PreviewMouseMove+=(s,e)=>{
                if (!down.HasValue || e.LeftButton!=MouseButtonState.Pressed || (e.GetPosition(this)-down.Value).Length<5) return;
                down=null;
                drag.ReleaseMouseCapture();
                var paths=file==null ? BatchPaths() : new[]{file};
                if (!Available(paths)) return;
                dialog=true;
                try { DragDrop.DoDragDrop(drag,new DataObject(DataFormats.FileDrop,paths),DragDropEffects.Copy); }
                catch (System.Runtime.InteropServices.COMException) { Notify("目标窗口未能接收文件"); }
                finally { dialog=false; }
            };
        }
    }
}
