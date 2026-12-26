using System;
using System.Drawing;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Orbit;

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
                set("limit");
                Assert(Placement.Pair(a,b).Result!=null && Read(h,true)==x && Read(k,true)==y && !Placement.CanUndo,"second constrained, both windows restored");
                Assert(Placement.Pair(a,b).Result==null,"pair before manual move");
                set("move");
                var manual=Read(k,true);
                Assert(manual!=right && Placement.Undo().Result!=null && !Placement.CanUndo && Read(h,true)==left && Read(k,true)==manual,"manual movement cancels undo for both");
                Assert(Placement.Pair(b,a).Result==null && Read(h)==Placement.Half(screen,true) && Read(k)==Placement.Half(screen,false),"reversed pair");
                Assert(Placement.Undo().Result==null && Read(h,true)==left && Read(k,true)==manual,"reversed pair restore");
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
