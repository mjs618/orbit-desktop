using System;
using System.Windows.Forms;
class Fixture {
  [STAThread] static void Main(string[] args) {
    var w=new Form {Text=args.Length==0 ? "Orbit 临时验收窗口" : "Orbit 配对验收 "+args[0],Width=270,Height=140,WindowState=args.Length==0 ? FormWindowState.Minimized : FormWindowState.Normal};
    var quit=new Timer {Interval=45000};
    quit.Tick+=delegate { w.Close(); };
    quit.Start();
    Application.Run(w);
  }
}
