using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Orbit
{
    internal static class Placement
    {
        [StructLayout(LayoutKind.Sequential)] struct Rect {
            public int L,T,R,B;
            public Rectangle Bounds { get { return Rectangle.FromLTRB(L,T,R,B); } }
        }
        [StructLayout(LayoutKind.Sequential)] struct MonitorInfo {
            public int Size;
            public Rect Monitor, Work;
            public int Flags;
        }
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] static extern bool IsWindowEnabled(IntPtr h);
        [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] static extern bool IsZoomed(IntPtr h);
        [DllImport("user32")] static extern int GetWindowLongW(IntPtr h,int index);
        [DllImport("user32")] static extern IntPtr MonitorFromWindow(IntPtr h,int flags);
        [DllImport("user32")] static extern bool GetMonitorInfoW(IntPtr monitor,ref MonitorInfo info);
        [DllImport("user32")] static extern bool GetWindowRect(IntPtr h,out Rect rect);
        [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr mode);
        [DllImport("user32",SetLastError=true)] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int width,int height,int flags);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h,int attribute,out Rect value,int size);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h,int attribute,out int value,int size);

        [DllImport("user32",SetLastError=true)] static extern IntPtr SendMessageTimeoutW(IntPtr h,int msg,IntPtr wp,IntPtr lp,int flags,int timeout,out IntPtr result);

        internal enum Layout { Equal, WideLeft, WideRight, Stacked }
        enum Action { Place, Adjust, Swap, Undo }
        sealed class Change {
            public Layout Layout;
            public WinItem Item;
            public IntPtr Monitor;
            public Rectangle Original, Applied, Work;
            public Rectangle? Written;
        }
        static volatile Change[] last;
        static int busy;
        public static bool Busy { get { return System.Threading.Volatile.Read(ref busy)!=0; } }
        public static bool CanUndo { get { return last!=null && !Busy; } }
        public static bool CanAdjust { get { var s=last; return s!=null && s.Length==2 && CanUndo; } }
        public static Layout CurrentLayout { get { var s=last; return s==null ? Layout.Equal : s[0].Layout; } }
        public static int Slot(WinItem item)
        {
            var s=last;
            return s==null || s.Length!=2 ? -1 : Array.FindIndex(s,c=>c.Item.Handle==item.Handle && c.Item.Pid==item.Pid);
        }
        public static Task<string> Snap(WinItem item,bool right) { return Move(Action.Place,new[]{item},Layout.Equal,right); }
        public static Task<string> Pair(WinItem left,WinItem right,Layout layout=Layout.Equal) { return Move(Action.Place,new[]{left,right},layout); }
        public static Task<string> Adjust(Layout layout) { return Move(Action.Adjust,null,layout); }
        public static Task<string> Swap() { return Move(Action.Swap); }
        public static Task<string> Undo() { return Move(Action.Undo); }

        internal static Rectangle Half(Rectangle work,bool right)
        {
            return Region(work,Layout.Equal,right);
        }

        internal static Rectangle Region(Rectangle work,Layout layout,bool second)
        {
            if (layout==Layout.Stacked) {
                int row=work.Top+work.Height/2;
                return Rectangle.FromLTRB(work.Left,second?row:work.Top,work.Right,second?work.Bottom:row);
            }
            int col=work.Left+(layout==Layout.WideLeft ? work.Width*2/3 : layout==Layout.WideRight ? work.Width/3 : work.Width/2);
            return Rectangle.FromLTRB(second?col:work.Left,work.Top,second?work.Right:col,work.Bottom);
        }

        internal static bool Same(WinItem item)
        {
            uint pid;
            return item!=null && item.Handle!=IntPtr.Zero && GetWindowThreadProcessId(item.Handle,out pid)!=0 && pid==item.Pid;
        }

        // Keep one physical-pixel context on a worker for the entire operation.
        static async Task<string> Move(Action action,WinItem[] items=null,Layout layout=Layout.Equal,bool right=false)
        {
            if (System.Threading.Interlocked.Exchange(ref busy,1)!=0) return "正在调整窗口，请稍后";
            try {
                // A refreshed result row must not redirect a pending move or its undo.
                if (items!=null) for (int i=0;i<items.Length;i++) {
                    var item=items[i];
                    if (item==null) return "窗口已关闭或不可用";
                    items[i]=new WinItem { Handle=item.Handle,Pid=item.Pid };
                }
                return await Task.Run(delegate {
                    var previous=SetThreadDpiAwarenessContext(new IntPtr(-4));
                    if (previous==IntPtr.Zero) return "无法确定屏幕缩放比例";
                    try { return Arrange(action,items,layout,right); }
                    finally { SetThreadDpiAwarenessContext(previous); }
                });
            } finally { System.Threading.Interlocked.Exchange(ref busy,0); }
        }

        static string Inspect(WinItem item,out Change state)
        {
            state=null;
            if (!Same(item)) return "窗口已关闭或不可用";
            var h=item.Handle;
            int cloaked;
            if (!IsWindowVisible(h) || !IsWindowEnabled(h) || DwmGetWindowAttribute(h,14,out cloaked,4)!=0 || cloaked!=0)
                return "此窗口暂不可操作";
            if (IsIconic(h) || IsZoomed(h)) return "请先将窗口还原到普通大小";
            const int Child=0x40000000, ThickFrame=0x40000;
            if ((GetWindowLongW(h,-16)&(Child|ThickFrame))!=ThickFrame) return "此窗口不支持调整大小";
            var monitor=MonitorFromWindow(h,0);
            var screen=new MonitorInfo { Size=Marshal.SizeOf(typeof(MonitorInfo)) };
            Rect bounds;
            if (!GetMonitorInfoW(monitor,ref screen) || !GetWindowRect(h,out bounds)) return "窗口位置不可用";
            state=new Change { Item=item, Monitor=monitor, Work=screen.Work.Bounds, Original=bounds.Bounds };
            if (bounds.Bounds==screen.Monitor.Bounds) return "请先退出全屏或选择普通窗口";
            return null;
        }

        static string Check(Change c,Rectangle expected)
        {
            Change now;
            string error=Inspect(c.Item,out now);
            if (error!=null) return error;
            return now.Monitor==c.Monitor && now.Work==c.Work && now.Original==expected ? null : "布局已改变，已取消操作";
        }

        static string Write(Change c,Rectangle expected,Rectangle target,out Rectangle? written)
        {
            written=null;
            if (!Same(c.Item)) return "窗口已关闭或不可用";
            var h=c.Item.Handle;
            IntPtr ignored;
            // Probe before synchronous placement. Queued asynchronous moves could arrive after rollback.
            if (SendMessageTimeoutW(h,0,IntPtr.Zero,IntPtr.Zero,2,200,out ignored)==IntPtr.Zero)
                return Marshal.GetLastWin32Error()==5 ? "没有调整此窗口的权限" : "窗口未响应";
            string error=Check(c,expected);
            if (error!=null || expected==target) return error;
            const int NoZOrder=4, NoActivate=16;
            if (!SetWindowPos(h,IntPtr.Zero,target.X,target.Y,target.Width,target.Height,NoZOrder|NoActivate))
                return Marshal.GetLastWin32Error()==5 ? "没有调整此窗口的权限" : "窗口拒绝调整";
            Rect actual;
            if (!Same(c.Item) || !GetWindowRect(h,out actual)) return "窗口已关闭或状态已改变";
            if (actual.Bounds!=expected) written=actual.Bounds;
            return actual.Bounds==target ? null : "窗口限制了可用大小";
        }

        static string Arrange(Action action,WinItem[] items,Layout layout,bool right)
        {
            bool undo=action==Action.Undo, reuse=action!=Action.Place;
            var saved=last;
            if (reuse && saved==null) return "没有可还原的布局";
            if (reuse && !undo && saved.Length!=2) return "请先选择两个窗口";
            if (action==Action.Swap) {
                layout=saved[0].Layout;
                saved=new[]{saved[1],saved[0]};
            }
            var changes=new Change[reuse?saved.Length:items.Length];
            bool changed=false;
            for (int i=0;i<changes.Length;i++) {
                var item=reuse?saved[i].Item:items[i];
                Change c;
                string error=Inspect(item,out c);
                if (error!=null) {
                    if (reuse && !Same(item)) last=null;
                    return error;
                }
                if (reuse) {
                    var old=saved[i];
                    if (c.Monitor!=old.Monitor || c.Work!=old.Work || c.Original!=old.Applied) {
                        last=null;
                        return "窗口位置已改变，已保留当前布局";
                    }
                }
                c.Layout=layout;
                if (undo) {
                    c.Applied=saved[i].Original;
                } else {
                    if (i>0 && changes[0].Item.Handle==item.Handle) return "请选择两个不同的窗口";
                    if (i>0 && (changes[0].Monitor!=c.Monitor || changes[0].Work!=c.Work)) return "请选择同一屏幕上的两个窗口";
                    Rect frame;
                    if (DwmGetWindowAttribute(item.Handle,9,out frame,16)!=0) return "无法确定窗口边界";
                    var region=Region(c.Work,layout,right || i>0);
                    var b=c.Original;
                    c.Applied=Rectangle.FromLTRB(region.Left+b.Left-frame.L,region.Top+b.Top-frame.T,
                        region.Right+b.Right-frame.R,region.Bottom+b.Bottom-frame.B);
                }
                changes[i]=c;
                changed |= c.Applied!=c.Original;
            }
            if (!changed) {
                if (undo) last=null;
                else if (!reuse && changes.Length==2) {
                    // Only a repeat on the very same pair may keep an older undo record.
                    for (int i=0;i<2;i++) {
                        var c=changes[i];
                        if (Slot(c.Item)!=i || saved[i].Applied!=c.Original || saved[i].Monitor!=c.Monitor || saved[i].Work!=c.Work) {
                            last=changes;
                            break;
                        }
                    }
                }
                return null;
            }

            string failure=null;
            foreach (var c in changes) {
                failure=Write(c,c.Original,c.Applied,out c.Written);
                if (failure!=null) break;
            }
            if (failure==null) {
                System.Threading.Thread.Sleep(40);
                foreach (var c in changes) {
                    failure=Check(c,c.Applied);
                    if (failure!=null) break;
                }
            }
            if (failure==null) {
                // Rollback uses the previous step. Undo always uses the pre-pair bounds of each window.
                if (reuse && !undo)
                    for (int i=0;i<changes.Length;i++) changes[i].Original=saved[i].Original;
                last=undo?null:changes;
                return null;
            }

            // Roll back only windows still at the position we wrote. Never replace a newer user layout.
            bool restored=true;
            for (int i=changes.Length-1;i>=0;i--) {
                var c=changes[i];
                if (!c.Written.HasValue) continue;
                Rectangle? ignored;
                if (Write(c,c.Written.Value,c.Original,out ignored)!=null) restored=false;
            }
            if (!restored) {
                if (reuse) last=null;
                return "窗口状态已改变，未能全部还原";
            }
            return failure;
        }
    }
}
