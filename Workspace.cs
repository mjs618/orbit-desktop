using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Orbit
{
    sealed partial class Assistant
    {
        bool pairing;
        Placement.Layout draftLayout;
        WinItem leftWindow;
        Action<DataObject> writeClipboard=data=>Clipboard.SetDataObject(data,true);
        void WireWorkspace()
        {
            Btn("QuickPair").Click+=delegate { Page(1); SetPairMode(true); };
            Btn("TogglePair").Click+=delegate { SetPairMode(!pairing); };
            foreach (Placement.Layout layout in Enum.GetValues(typeof(Placement.Layout))) {
                Btn("Pair"+layout).Click+=async delegate {
                    if (Placement.Busy) return;
                    if (pairing) {
                        draftLayout=layout;
                        ShowLayouts();
                        query.Focus();
                    } else AfterMove(await Placement.Adjust(layout));
                };
            }
            Btn("SwapPair").Click+=async delegate { AfterMove(await Placement.Swap()); };
            Btn("AllFiles").Click+=delegate { CopyBatch(false); };
            Btn("AllPaths").Click+=delegate { CopyBatch(true); };
            AttachTransfer(Btn("AllFiles"),null);
        }

        static string Side(Placement.Layout layout,int slot)
        {
            if (layout==Placement.Layout.Stacked) return slot==0 ? "上方" : "下方";
            return slot==0 ? "左侧" : "右侧";
        }
        void ShowLayouts()
        {
            bool adjust=Placement.CanAdjust && SearchIncludes("SearchWindows") && !pairing;
            Btn("UndoLayout").Visibility=ShowIf(Placement.CanUndo && !pairing);
            UI<UniformGrid>("PairLayouts").Visibility=ShowIf(pairing || adjust);
            Btn("SwapPair").Visibility=ShowIf(adjust);
            if (!pairing && !adjust) return;
            var layout=pairing ? draftLayout : Placement.CurrentLayout;
            foreach (Button button in UI<UniformGrid>("PairLayouts").Children)
                if (button.Name!="SwapPair") MarkChoice(button,button.Name=="Pair"+layout);
            if (!pairing) return;
            string first=Side(layout,0);
            Txt("LeftSlot").Text=leftWindow==null ? "选择"+first+"窗口" : first+"  ·  "+leftWindow.Title;
            Txt("RightSlot").Text=(leftWindow==null ? "选择" : "请选择")+Side(layout,1)+"窗口";
        }
        void SetPairMode(bool on,Placement.Layout layout=Placement.Layout.Equal)
        {
            pairing=on;
            draftLayout=layout;
            leftWindow=null;
            UI<Grid>("PairBar").Visibility=ShowIf(on);
            Btn("TogglePair").Content=on ? "取消并排" : "双窗并排";
            Txt("LeftSlot").Text="";
            Txt("LeftSlot").ToolTip=null;
            UI<Border>("RightSlotBox").Background=Ink("#1B2A3B");
            UI<UniformGrid>("SearchKinds").Visibility=ShowIf(!on);
            if (on) query.Clear();
            if (page==1 && !compact) { Filter(); query.Focus(); }
        }
        async void ChoosePair(WinItem item)
        {
            if (Placement.Busy) return;
            if (leftWindow==null) {
                leftWindow=new WinItem { Handle=item.Handle,Pid=item.Pid,Title=item.Title };
                Txt("LeftSlot").ToolTip=item.Title;
                UI<Border>("RightSlotBox").Background=Ink("#225579");
                query.Clear();
                Filter(); query.Focus();
                return;
            }
            var left=leftWindow;
            string error=await Placement.Pair(left,item,draftLayout);
            if (closing) return;
            if (leftWindow==left && error==null) {
                if (searchKind!=Btn("SearchAll")) searchKind=Btn("SearchWindows");
                SetPairMode(false);
                query.Clear();
                Notify("已分屏，可直接调比例或交换位置");
            } else if (leftWindow==left && !Placement.Same(left)) {
                SetPairMode(true,draftLayout);
                Refresh();
                error="第一扇窗口已关闭，请重新选择";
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
