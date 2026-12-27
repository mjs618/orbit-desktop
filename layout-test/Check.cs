using System;
using System.Drawing;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Orbit;
using Layout=Orbit.Placement.Layout;

class Check {
    [StructLayout(LayoutKind.Sequential)] struct Rect {
        public int L,T,R,B;
        public Rectangle Bounds { get {return Rectangle.FromLTRB(L,T,R,B);} }
    }
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h,int attr,out Rect value,int size);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr h,out Rect r);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    static Rectangle Read(IntPtr h,bool outer=false) {
        Rect rect;
        if (outer ? !GetWindowRect(h,out rect) : DwmGetWindowAttribute(h,9,out rect,16)!=0) throw new Exception("window unavailable");
        return rect.Bounds;
    }
    static void Assert(bool status,string label) {
        if (!status) throw new Exception("Failed "+label);
        Console.WriteLine("ok "+label);
    }
    static void CheckRegions(Layout layout,int split) {
        var work=new Rectangle(-1921,-380,1001,733);
        var first=Placement.Region(work,layout,false);
        var second=Placement.Region(work,layout,true);
        bool stacked=layout==Layout.Stacked;
        var expectedFirst=Rectangle.FromLTRB(work.Left,work.Top,stacked?work.Right:work.Left+split,stacked?work.Top+split:work.Bottom);
        var expectedSecond=Rectangle.FromLTRB(stacked?work.Left:work.Left+split,stacked?work.Top+split:work.Top,work.Right,work.Bottom);
        Assert(first==expectedFirst && second==expectedSecond,"odd work area, exact coverage "+layout);
    }
    static bool Matches(IntPtr first,IntPtr second,Rectangle screen,Layout layout) {
        return Placement.CanAdjust && Placement.CanUndo && Placement.CurrentLayout==layout
            && Read(first)==Placement.Region(screen,layout,false) && Read(second)==Placement.Region(screen,layout,true);
    }
    class Target : Form {
        protected override bool ShowWithoutActivation { get {return true;} }
        public bool LimitNext;
        protected override void WndProc(ref Message m) {
            // Refuse the requested width once, then allow rollback.
            if (LimitNext && m.Msg==0x46 && (Marshal.ReadInt32(m.LParam,2*IntPtr.Size+16)&1)==0) {
                LimitNext=false;
                int width=2*IntPtr.Size+8;
                Marshal.WriteInt32(m.LParam,width,Marshal.ReadInt32(m.LParam,width)+47);
            }
            base.WndProc(ref m);
        }
    }
    static void Pairs(WinItem a,ProcessStartInfo launch,Rectangle screen) {
        using (var p=Process.Start(launch)) {
            var h=a.Handle;
            var k=new IntPtr(long.Parse(p.StandardOutput.ReadLine()));
            var b=new WinItem { Handle=k,Pid=(uint)p.Id };
            Action<string> set=cmd=>{ p.StandardInput.WriteLine(cmd); p.StandardInput.Flush(); p.StandardOutput.ReadLine(); System.Threading.Thread.Sleep(90); };
            System.Threading.Thread.Sleep(250);
            var x=Read(h,true);
            try {
                set("move");
                var y=Read(k,true);
                var focus=GetForegroundWindow();
                Assert(Placement.Pair(a,a).Result!=null && Placement.Pair(a,null).Result!=null && Read(h,true)==x,"distinct valid windows required");
                Assert(Placement.Pair(a,new WinItem { Handle=k,Pid=a.Pid }).Result!=null && Read(h,true)==x && Read(k,true)==y,"wrong PID of partner declined");
                Assert(Placement.Pair(a,b).Result==null && Read(h)==Placement.Half(screen,false) && Read(k)==Placement.Half(screen,true),"pair on same work area");
                var left=Read(h,true); var right=Read(k,true);
                Assert(Placement.Pair(a,b).Result==null && Placement.CanUndo,"no-op preserves undo");
                set("limit");
                Assert(Placement.Undo().Result!=null && Read(h,true)==left && Read(k,true)==right && Placement.CanUndo,"failed pair undo rolls both back");
                b.Handle=IntPtr.Zero;
                Assert(Placement.Undo().Result==null && Read(h,true)==x && Read(k,true)==y && !Placement.CanUndo,"pair exact undo");
                b.Handle=k;
                Assert(Placement.Pair(a,b,Layout.WideLeft).Result==null && Matches(h,k,screen,Layout.WideLeft),"start with wide left");
                set("limit");
                Assert(Placement.Adjust(Layout.WideRight).Result!=null && Matches(h,k,screen,Layout.WideLeft),"refused resize rolls back and keeps undo");
                set("limit");
                Assert(Placement.Swap().Result!=null && Matches(h,k,screen,Layout.WideLeft),"refused swap preserves positions and order");
                Assert(Placement.Swap().Result==null && Matches(k,h,screen,Layout.WideLeft),"swap keeps wide side");
                Assert(Placement.Adjust(Layout.WideRight).Result==null && Matches(k,h,screen,Layout.WideRight),"ratio change keeps swapped order");
                Assert(Placement.Adjust(Layout.Stacked).Result==null && Matches(k,h,screen,Layout.Stacked),"switch to stacked");
                Assert(Placement.Swap().Result==null && Matches(h,k,screen,Layout.Stacked),"swap top and bottom");
                Assert(Placement.Adjust(Layout.Equal).Result==null && Matches(h,k,screen,Layout.Equal),"return to equal");
                Assert(Placement.Swap().Result==null && Matches(k,h,screen,Layout.Equal),"swap before undo");
                Assert(Placement.Undo().Result==null && Read(h,true)==x && Read(k,true)==y && !Placement.CanUndo && !Placement.CanAdjust,"one undo restores pre-pair bounds after all adjustments");
                set("limit");
                Assert(Placement.Pair(a,b).Result!=null && Read(h,true)==x && Read(k,true)==y && !Placement.CanUndo,"second constrained, both windows restored");
                Assert(Placement.Pair(a,b).Result==null,"pair before manual move");
                set("move");
                var manual=Read(k,true);
                Assert(manual!=right && Placement.Undo().Result!=null && !Placement.CanUndo && Read(h,true)==left && Read(k,true)==manual,"manual movement cancels undo for both");
                Assert(Placement.Pair(b,a).Result==null && Read(h)==Placement.Half(screen,true) && Read(k)==Placement.Half(screen,false),"reversed pair");
                Assert(Placement.Undo().Result==null && Read(h,true)==left && Read(k,true)==manual,"reversed pair restore");
                foreach(bool swap in new[]{false,true}) {
                    Assert(Placement.Pair(a,b).Result==null && Matches(h,k,screen,Layout.Equal),"pair before external move");
                    set("move");
                    var error=swap?Placement.Swap().Result:Placement.Adjust(Layout.Stacked).Result;
                    Assert(error!=null && !Placement.CanAdjust && !Placement.CanUndo && Read(h,true)==left && Read(k,true)==manual,
                        "manual movement cancels "+(swap?"swap":"adjustment"));
                }
                // Leave only a single-window undo, then let the partner itself return to the right half.
                Assert(Placement.Snap(a,true).Result==null && Placement.Snap(a,false).Result==null && Placement.CanUndo && !Placement.CanAdjust,"single undo before no-op pair");
                set("unmove");
                Assert(Read(h,true)==left && Read(k,true)==right && Placement.Pair(a,b).Result==null && Matches(h,k,screen,Layout.Equal),"no-op pair replaces single undo");
                Assert(Placement.Swap().Result==null && Matches(k,h,screen,Layout.Equal),"swap newly bound pair");
                Assert(Placement.Undo().Result==null && Read(h,true)==left && Read(k,true)==right && !Placement.CanUndo,"restore both already aligned windows");
                set("move");
                Assert(GetForegroundWindow()==focus && Screen.FromHandle(h).WorkingArea==screen,"pair keeps focus and work area");
                set("fixed");
                Assert(Placement.Pair(b,a).Result!=null && Placement.Pair(a,b).Result!=null && Read(h,true)==left,"non-resizable pair declined before move");
                set("resizable");
                Assert(Placement.Pair(b,a).Result==null && Placement.CanUndo,"pair before partner exits");
            } finally {
                if (!p.HasExited) { set("close"); p.WaitForExit(3000); }
            }
            var unchanged=Read(h,true);
            Assert(p.HasExited && Placement.Pair(a,b).Result!=null && Read(h,true)==unchanged,"closed partner rejected");
            Assert(Placement.Undo().Result!=null && !Placement.CanUndo && Read(h,true)==unchanged,"partner exit cancels whole undo");
        }
    }
    [STAThread]
    static void Main(string[] args) {
        if (args.Length==1) {
            var target=new Target { Text="Orbit test • layout",ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(230,177,435,287) };
            var timer=new Timer { Interval=15000 };
            timer.Tick+=delegate { target.Close(); };
            timer.Start();
            target.Shown+=delegate {
                Console.WriteLine(target.Handle.ToInt64());
                var reader=new System.Threading.Thread(delegate() {
                    string cmd;
                    while ((cmd=Console.ReadLine())!=null) {
                        target.Invoke(new Action(delegate {
                            if (cmd=="move") target.Left+=25;
                            else if(cmd=="unmove") target.Left-=25;
                            else if(cmd=="limit") target.LimitNext=true;
                            else if(cmd=="min") target.WindowState=FormWindowState.Minimized;
                            else if(cmd=="max") target.WindowState=FormWindowState.Maximized;
                            else if(cmd=="close") target.Close();
                            else if(cmd=="fixed") target.FormBorderStyle=FormBorderStyle.FixedSingle;
                            else if(cmd=="resizable") target.FormBorderStyle=FormBorderStyle.Sizable;
                        }));
                        Console.WriteLine("done");
                        if(cmd=="close") break;
                    }
                }) { IsBackground=true };
                reader.Start();
            };
            Application.Run(target);
            return;
        }
        var area=new Rectangle(-1921,-380,1921,1040);
        var l=Placement.Half(area,false);var r=Placement.Half(area,true);
        Assert(l.Left==area.Left && l.Right==r.Left && r.Right==0 && l.Top==r.Top && l.Bottom==area.Bottom && r.Width==961,"negative origin, odd width, adjacent halves");
        CheckRegions(Layout.Equal,500);
        CheckRegions(Layout.WideLeft,667);
        CheckRegions(Layout.WideRight,333);
        CheckRegions(Layout.Stacked,366);
        Assert(Placement.Snap(null,false).Result!=null && Placement.Undo().Result!=null,"no target, no undo");
        var launch=new ProcessStartInfo(Application.ExecutablePath,"fixture") {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
        };
        using (var p=Process.Start(launch)) {
            IntPtr h=new IntPtr(long.Parse(p.StandardOutput.ReadLine()));
            var item=new WinItem {Handle=h,Pid=(uint)p.Id};
            Action<string> set=cmd=>{ p.StandardInput.WriteLine(cmd); p.StandardInput.Flush(); p.StandardOutput.ReadLine(); System.Threading.Thread.Sleep(90); };
            System.Threading.Thread.Sleep(250);
            try {
                var screen=Screen.FromHandle(h).WorkingArea;
                var original=Read(h,true);
                Assert(Placement.Snap(new WinItem { Handle=h,Pid=(uint)p.Id+1 },false).Result!=null && Read(h,true)==original,"wrong PID declined");
                var focus=GetForegroundWindow();
                foreach(bool right in new[]{false,true}) {
                    var result=Placement.Snap(item,right).Result;
                    Console.WriteLine("work="+screen+" frame="+Read(h)+" error="+result);
                    Assert(result==null && Read(h)==Placement.Half(screen,right),"visible work area "+(right?"right":"left"));
                    Assert(!Placement.CanAdjust && Placement.Adjust(Layout.Stacked).Result!=null && Placement.Swap().Result!=null
                        && Read(h)==Placement.Half(screen,right),"single snap rejects pair controls");
                    Assert(Placement.CanUndo && Placement.Undo().Result==null && Read(h,true)==original && !Placement.CanUndo,"exact undo");
                }
                Assert(Screen.FromHandle(h).WorkingArea==screen,"work area unchanged");
                Assert(GetForegroundWindow()==focus,"no focus change");
                Assert(Placement.Snap(item,false).Result==null,"setup manual move");
                set("move");
                var changed=Read(h,true);
                Assert(Placement.Undo().Result!=null && !Placement.CanUndo && Read(h,true)==changed,"external move preserved");
                Pairs(item,launch,screen);
                set("fixed");
                Assert(Placement.Snap(item,true).Result!=null,"fixed-size declined");
                set("max");
                Assert(Placement.Snap(item,true).Result!=null,"maximized declined");
                set("min");
                Assert(Placement.Snap(item,true).Result!=null,"minimized declined");
            } finally {
                if (!p.HasExited) { set("close"); p.WaitForExit(3000); }
            }
            Assert(p.HasExited && Placement.Snap(item,false).Result!=null,"closed target declined");
        }
    }
}
