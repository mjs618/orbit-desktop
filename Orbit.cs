using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Forms = System.Windows.Forms;
using ShapePath = System.Windows.Shapes.Path;

[assembly: AssemblyTitle("Orbit 桌面助手")]
[assembly: AssemblyVersion("0.8.6.0")]
namespace Orbit
{
    sealed partial class Assistant : Window
    {
        [STAThread]
        public static void Main()
        {
            bool first;
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\OrbitDesktop-78ddef37",out first))
            {
                if (!first) { wake.Set(); return; }
                var app = new Application();
                var orbit = new Assistant();
                orbit.UsePosition(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"OrbitDesktop","position.txt"));
                var watch = ThreadPool.RegisterWaitForSingleObject(wake, delegate {
                    orbit.Dispatcher.BeginInvoke((Action)orbit.Open);
                }, null, -1, false);
                app.Run(orbit);
                watch.Unregister(null);
            }
        }

        readonly Grid root;
        readonly Button[] tabs;
        readonly TextBox query;
        Button searchKind;
        readonly Forms.NotifyIcon tray;
        readonly Forms.ToolStripMenuItem laterItem=new Forms.ToolStripMenuItem("稍后提醒");
        readonly DispatcherTimer refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(15) };
        readonly DispatcherTimer notice = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        readonly List<string> files = new List<string>();
        List<WinItem> windows = new List<WinItem>();
        MeterInfo meter = new MeterInfo();
        string[] previousFiles;
        // Null follows additions until the first manual selection. An empty set means none.
        HashSet<string> picked, previousPicked;
        int selected;
        bool compact, pinned, dialog, busy, closing;
        int page;
        Point? dragStart;
        Point? anchor;
        string positionFile;
        readonly ContextMenu menu = new ContextMenu();
        T UI<T>(string name) where T:FrameworkElement { return (T)root.FindName(name); }
        TextBlock Txt(string name) { return UI<TextBlock>(name); }
        Button Btn(string name) { return UI<Button>(name); }
        static Visibility ShowIf(bool yes) { return yes ? Visibility.Visible : Visibility.Collapsed; }
        static SolidColorBrush Ink(string hex) { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }

        public Assistant()
        {
            using (var xaml = Assembly.GetExecutingAssembly().GetManifestResourceStream("Panel.xaml"))
                root = (Grid)XamlReader.Load(xaml);
            Title = "Orbit 桌面助手";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Foreground = Ink("#F1F5FC");
            FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
            FontSize = 13;
            ShowInTaskbar = false;
            Topmost = true;
            Content = root;
            tabs = new[] { Btn("Home"), Btn("Find"), Btn("Stash"), Btn("Activity"), Btn("Library") };
            query = UI<TextBox>("Query");
            searchKind=Btn("SearchAll");
            foreach (Button kind in UI<UniformGrid>("SearchKinds").Children)
                kind.Click+=delegate { ChooseKind(kind); };
            Btn("SearchWider").Click+=delegate { ChooseKind(Btn("SearchAll")); };
            foreach (var tab in tabs)
                tab.Click += (s,e) => Page(Array.IndexOf(tabs, (Button)s));
            WireText(); WireWorkspace(); WireInbox();
            UI<UniformGrid>("Navigation").SizeChanged+=delegate { MoveTab(false); };
            UI<Grid>("Compact").MouseEnter+=delegate { Greet("MiniCompanion"); };
            Btn("PulseAction").MouseEnter+=delegate { Greet("Companion"); };
            Btn("PillHome").Click+=delegate { Expand(true); };
            Btn("Pill").Click += delegate { Open(); };
            Btn("Fold").Click += delegate { Fold(); };
            Btn("Pin").Click += delegate {
                pinned = !pinned;
                var pin = Btn("Pin");
                pin.Background = pinned ? Ink("#304969") : Brushes.Transparent;
                pin.ToolTip = pinned ? "取消保持展开" : "保持展开";
                AutomationProperties.SetName(pin, (string)pin.ToolTip);
            };
            Btn("More").Click += delegate { Popup(Btn("More")); };
            Btn("Reload").Click += delegate { Refresh(); };
            Btn("RecentLink").Click += delegate { OpenDay(null); };
            Btn("QuickFind").Click += delegate { Page(1); query.SelectAll(); };
            Btn("UndoLayout").Click += async delegate { AfterMove(await Placement.Undo()); };
            var hotkey=new MenuItem { Header="全局搜索   Ctrl + Alt + K",IsCheckable=true, ToolTip="仅本次运行生效" };
            hotkey.Click+=delegate {
                if (!SetShortcut(hotkey.IsChecked)) {
                    hotkey.IsChecked=!hotkey.IsChecked;
                    if (compact) Open();
                    Notify("快捷键被占用或当前不可用");
                }
            };
            menu.Items.Add(hotkey);
            AddAction("移回顶部中央", delegate { Center(); RememberPosition(); });
            AddAction("后台跟进新结果", FollowResults);
            AddAction("隐藏到托盘", delegate { StopFollowing(); StopWatching(); Fold(); Hide(); });
            menu.Items.Add(new Separator());
            AddAction("退出 Orbit", Close);
            MouseRightButtonUp += (s,e) => { if (!(e.OriginalSource is TextBox) && !query.IsMouseOver && !Box("TextContent").IsMouseOver && !Box("TextTitle").IsMouseOver && !Box("ReplyText").IsMouseOver && !Box("ReplyQuery").IsMouseOver && !Box("SessionQuery").IsMouseOver && !Box("RemindMinutes").IsMouseOver) Popup(null); };
            AttachDrag(UI<Grid>("Header"));
            AttachDrag(UI<Grid>("Compact"));
            Btn("Clear").Click += delegate { query.Clear(); query.Focus(); };
            query.TextChanged += delegate { if (!compact && page==1 && reply==null) Filter(); };
            query.PreviewKeyDown += (s,e) => { if (SearchKey(e.Key,Keyboard.Modifiers)) e.Handled=true; };
            PreviewKeyDown += (s,e) => {
                if (reply!=null && !menu.IsOpen && !dialog && ReaderKey(e.Key==Key.System ? e.SystemKey : e.Key,Keyboard.Modifiers)) {
                    e.Handled=true; return;
                }
                if (page==3 && Btn("UndoSeen").IsVisible && !dialog && !menu.IsOpen && reminder==null &&
                    !(Keyboard.FocusedElement is TextBox) && e.Key==Key.Z && Keyboard.Modifiers==ModifierKeys.Control) {
                    RestoreUnread(); e.Handled=true; return;
                }
                if (!compact && page==4 && editing && e.Key==Key.S && Keyboard.Modifiers==ModifierKeys.Control && !dialog && !menu.IsOpen) {
                    Commit(false); e.Handled=true;
                }
                if (!compact && page==2 && !dialog && !menu.IsOpen && FileKey(e.Key,Keyboard.Modifiers)) {
                    e.Handled=true; return;
                }
                if (e.Key==Key.K && Keyboard.Modifiers==ModifierKeys.Control && !dialog && !menu.IsOpen) {
                    if (compact) Open();
                    Page(1); query.SelectAll(); e.Handled=true;
                }
            };
            KeyDown += (s,e) => {
                if (e.Key != Key.Escape || menu.IsOpen || dialog) return;
                if (reminder!=null) CloseReminder();
                else if (reply!=null) CloseReply(true);
                else if (page==1 && query.Text.Length>0) query.Clear();
                else if (pairing) SetPairMode(false);
                else if (page==1 && searchKind!=Btn("SearchAll")) ChooseKind(Btn("SearchAll"));
                else if (page==3 && Box("SessionQuery").Text.Length>0) Box("SessionQuery").Clear();
                else if (page==3 && dayFilter.HasValue) ClearDay();
                else if (page==4 && editing) LeaveEditor();
                else Fold();
                e.Handled = true;
            };
            Btn("AddFile").Click += delegate { ChooseFiles(); };
            Btn("Paste").Click += delegate { Paste(); };
            Btn("FileSelectAll").Click += delegate { SelectFiles(picked!=null && picked.Count!=files.Count); };
            Btn("RemoveAll").Click += delegate { RemoveStaged(BatchPaths()); };
            Btn("Undo").Click += delegate {
                if (previousFiles==null) return;
                files.Clear();
                files.AddRange(previousFiles);
                picked=previousPicked;
                previousPicked=null;
                previousFiles=null;
                FileRows();
            };
            AllowDrop = true;
            PreviewDragOver += (s,e) => {
                bool valid = e.Data.GetDataPresent(DataFormats.FileDrop) && (e.AllowedEffects & DragDropEffects.Copy) != 0;
                e.Effects = valid ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            };
            PreviewDrop += (s,e) => {
                e.Effects = DragDropEffects.None;
                if (e.Data.GetDataPresent(DataFormats.FileDrop) && (e.AllowedEffects & DragDropEffects.Copy) != 0) {
                    var paths = e.Data.GetData(DataFormats.FileDrop) as string[];
                    if (paths != null) { Open(); Page(2); AddFiles(paths); e.Effects = DragDropEffects.Copy; }
                }
                e.Handled = true;
            };
            tray = new Forms.NotifyIcon { Text = Title, Icon = System.Drawing.Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location) };
            showTrayNotice=(title,text)=>tray.ShowBalloonTip(5000,title,text,Forms.ToolTipIcon.Info);
            var actions = new Forms.ContextMenuStrip();
            actions.Items.Add("打开 Orbit", null, delegate { Open(); });
            pendingItem.Click+=delegate { OpenPending(); };
            actions.Items.Add(pendingItem);
            laterItem.Click+=delegate { OpenLater(); };
            actions.Items.Add(laterItem);
            stopItem.Click+=delegate { if (!IsVisible) { StopFollowing(); StopWatching(); } };
            actions.Items.Add(stopItem);
            actions.Items.Add("移回顶部中央", null, delegate { Open(); Center(); RememberPosition(); });
            actions.Items.Add("退出 Orbit", null, delegate { Close(); });
            tray.ContextMenuStrip = actions;
            tray.BalloonTipClicked += delegate { if(due>0 && unread==0) OpenLater(); else OpenPending(); };
            tray.MouseClick += (s,e) => { if (e.Button == Forms.MouseButtons.Left) Open(); };
            refresh.Tick += delegate {
                if (IsVisible) Refresh();
                else if (following && (watcher==null || DateTime.UtcNow-lastPulse>=TimeSpan.FromSeconds(55))) Fetch(false);
            };
            notice.Tick += delegate { notice.Stop(); UI<Border>("Toast").Visibility = Visibility.Collapsed; };
            Deactivated += delegate {
                if (IsVisible && !closing && !dialog && !menu.IsOpen && !pinned) Fold();
            };
            Closing += (s,e)=>{
                if (pasting) { e.Cancel=true; closeAfterPaste=true; }
                else if (Dirty && !closing) {
                    dialog=true;
                    var answer=MessageBox.Show(this,"有未保存的常用语，确定放弃修改并退出吗？","Orbit",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No);
                    dialog=false;
                    if (answer!=MessageBoxResult.Yes) { e.Cancel=true; Open(); Page(4); }
                }
                if (!e.Cancel) { closing=true; if (shortcut) SetShortcut(false); }
            };
            Closed += delegate {
                refresh.Stop(); notice.Stop(); alarm.Stop(); StopFollowing(); StopWatching(); ClearUnused();
                tray.Visible = false;
                actions.Dispose(); tray.Icon.Dispose(); tray.Dispose();
            };
            SetupDial();
            Resize(false, SystemParameters.WorkArea);
            Center();
            Page(0);
            FileRows();
            Loaded += delegate {
                tray.Visible = true;
                pulse.Tick+=delegate { pulse.Stop(); if (IsVisible || following) Fetch(false); };
                Refresh(); refresh.Start();
            };
        }

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd,int id);
        bool shortcut;
        bool SetShortcut(bool enable)
        {
            if (enable==shortcut) return true;
            var handle=new WindowInteropHelper(this).Handle;
            var source=HwndSource.FromHwnd(handle);
            if (source==null) return false;
            if (enable) {
                if (!RegisterHotKey(handle,1,0x4003,0x4B)) return false; // MOD_NOREPEAT | CTRL | ALT, K
                source.AddHook(ShortcutMessage);
            } else {
                if (!UnregisterHotKey(handle,1)) return false;
                source.RemoveHook(ShortcutMessage);
            }
            shortcut=enable;
            return true;
        }
        IntPtr ShortcutMessage(IntPtr hwnd,int msg,IntPtr id,IntPtr key,ref bool handled)
        {
            if (msg==0x312 && id.ToInt32()==1 && !closing && !dialog) {
                handled=true;
                menu.IsOpen=false;
                Open();
                Page(1); query.SelectAll();
            }
            return IntPtr.Zero;
        }
        void AddAction(string name, Action action)
        {
            var item = new MenuItem { Header = name };
            item.Click += delegate { action(); };
            menu.Items.Add(item);
        }
        void Popup(FrameworkElement target)
        {
            menu.PlacementTarget = target ?? root;
            menu.Placement = target == null ? PlacementMode.MousePoint : PlacementMode.Bottom;
            menu.IsOpen = true;
        }
        void AttachDrag(FrameworkElement bar)
        {
            bar.PreviewMouseLeftButtonDown += (s,e) => {
                if (bar == UI<Grid>("Header") && (Btn("Pin").IsMouseOver || Btn("More").IsMouseOver || Btn("Fold").IsMouseOver)) return;
                dragStart = e.GetPosition(this);
            };
            bar.PreviewMouseMove += (s,e) => {
                if (!dragStart.HasValue || e.LeftButton != MouseButtonState.Pressed || (e.GetPosition(this) - dragStart.Value).Length < 5) return;
                dragStart = null;
                Mouse.Capture(null);
                if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove();
                Clamp(WorkArea());
                RememberPosition();
                e.Handled = true;
            };
            PreviewMouseLeftButtonUp += delegate { dragStart = null; };
        }
        Rect WorkArea()
        {
            var source = PresentationSource.FromVisual(this);
            if (source == null || source.CompositionTarget == null) return SystemParameters.WorkArea;
            var pixels = source.CompositionTarget.TransformToDevice;
            var area = Forms.Screen.FromPoint(new System.Drawing.Point(
                (int)((Left+Width/2)*pixels.M11),(int)((Top+Height/2)*pixels.M22))).WorkingArea;
            return new Rect(area.Left/pixels.M11, area.Top/pixels.M22, area.Width/pixels.M11, area.Height/pixels.M22);
        }
        void UsePosition(string path)
        {
            positionFile=path;
            try {
                if (!File.Exists(path) || new FileInfo(path).Length>64) return;
                var values=File.ReadAllText(path).Trim().Split(',');
                int x,y;
                if (values.Length!=2 || !int.TryParse(values[0],out x) || !int.TryParse(values[1],out y)) return;
                anchor=new Point(x,y);
                Left=x-Width/2; Top=y;
                SourceInitialized+=delegate {
                    var area=WorkArea();
                    if (!area.Contains(anchor.Value)) { Center(); anchor=null; area=SystemParameters.WorkArea; }
                    Fold();
                    Clamp(area);
                };
            } catch (IOException) {} catch (UnauthorizedAccessException) {}
        }
        void RememberPosition()
        {
            anchor=new Point(Math.Round(Left+Width/2),Math.Round(Top));
            if (positionFile==null) return;
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(positionFile));
                File.WriteAllText(positionFile,anchor.Value.X+","+anchor.Value.Y);
            }
            catch (IOException) { Notify("无法保存窗口位置"); }
            catch (UnauthorizedAccessException) { Notify("没有保存窗口位置的权限"); }
        }
        void Center()
        {
            var area = SystemParameters.WorkArea;
            Left = area.Left + Math.Round((area.Width - Width)/2);
            Top = area.Top;
            anchor=null;
        }
        void Clamp(Rect area)
        {
            Left = Math.Max(area.Left, Math.Min(Left, area.Right-Width));
            Top = Math.Max(area.Top, Math.Min(Top, area.Bottom-Height));
        }
        void Resize(bool small, Rect area)
        {
            double middle = Left + Width/2;
            compact = small;
            Width = Math.Min(area.Width, small ? 284 : 464);
            Height = Math.Min(area.Height, small ? 68 : 632);
            UI<Grid>("Panel").Visibility = ShowIf(!small);
            UI<Grid>("Compact").Visibility = ShowIf(small);
            UI<Border>("Shape").CornerRadius = new CornerRadius(small ? 22 : 26);
            if (anchor.HasValue) { middle=anchor.Value.X; Top=anchor.Value.Y; }
            if (!double.IsNaN(middle)) { Left = Math.Round(middle-Width/2); Clamp(area); }
            if (IsVisible && SystemParameters.ClientAreaAnimation) {
                var scale = new ScaleTransform();
                root.RenderTransformOrigin = new Point(.5,0);
                root.RenderTransform = scale;
                var animation = Ease(small ? .88 : .90,1,175);
                scale.BeginAnimation(ScaleTransform.ScaleXProperty,animation);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty,animation);
            }
        }
        static DoubleAnimation Ease(double from,double to,int ms)
        {
            return new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(ms)) {
                FillBehavior=FillBehavior.Stop,EasingFunction=new CubicEase { EasingMode=EasingMode.EaseOut } };
        }
        void Greet(string name)
        {
            var planet=UI<Control>(name);
            if (!planet.IsVisible || !SystemParameters.ClientAreaAnimation) return;
            planet.ApplyTemplate();
            var eyes=(Grid)planet.Template.FindName("Eyes",planet);
            var blink=new ScaleTransform();
            eyes.RenderTransform=blink;
            var close=Ease(1,.09,85);
            close.AutoReverse=true;
            blink.BeginAnimation(ScaleTransform.ScaleYProperty,close);
            var lift=new TranslateTransform();
            planet.RenderTransform=lift;
            var hop=Ease(0,-planet.Height*.09,240);
            hop.AutoReverse=true;
            lift.BeginAnimation(TranslateTransform.YProperty,hop);
        }
        void MoveTab(bool animate)
        {
            var tab=tabs[page];
            if (tab.ActualWidth==0) return;
            var track=UI<Border>("TabTrack");
            track.Width=tab.ActualWidth;
            double x=tab.TranslatePoint(new Point(),UI<UniformGrid>("Navigation")).X;
            var offset=track.RenderTransform as TranslateTransform;
            if (offset==null) track.RenderTransform=new TranslateTransform(x,0);
            else {
                double from=offset.X;
                offset.X=x;
                offset.BeginAnimation(TranslateTransform.XProperty,animate && SystemParameters.ClientAreaAnimation ? Ease(from,x,155) : null);
            }
        }
        void Fold()
        {
            if (compact) return;
            UI<Border>("Toast").Visibility = Visibility.Collapsed;
            if (pairing) SetPairMode(false);
            CloseReply();
            CloseReminder();
            dayFilter=null;
            searchKind=Btn("SearchAll");
            foreach (var input in new[]{query,Box("SessionQuery")}) {
                input.IsUndoEnabled=false;
                input.Clear();
                input.IsUndoEnabled=true;
            }
            UI<StackPanel>("WindowRows").Children.Clear();
            Resize(true, WorkArea());
        }
        internal void Open() { Expand(false); }
        void Expand(bool home)
        {
            if (closing) return;
            StopFollowing();
            if (compact) Resize(false,WorkArea());
            if (!IsVisible) Show();
            Activate();
            if (!home && due+unread>0) { scope=due>0 ? (unread>0 ? 4 : 3) : 0; dayFilter=null; Box("SessionQuery").Clear(); }
            Page(home ? 0 : page==4 && editing ? 4 : due+unread>0 ? 3 : page==2 && files.Count>0 ? 2 : 0);
            if (inboxHome!=null) ScanHistory();
            Refresh();
        }
        void Page(int i)
        {
            bool changed=page!=i;
            if (changed) {
                UI<Border>("Toast").Visibility=Visibility.Collapsed;
                if (editing) EditorStatus();
            }
            page = i;
            if (changed) MoveTab(true);
            if (i!=3) CloseReminder();
            if (pairing && i!=1) SetPairMode(false);
            if (reply!=null) CloseReply();
            UI<Grid>("LibraryPanel").Visibility=ShowIf(i==4);
            if (i==4) RenderLibrary();
            for (int k=0;k<tabs.Length;k++) {
                tabs[k].Foreground = k==i ? Ink("#EDFCFF") : Ink("#C0CDE0");
                tabs[k].FontWeight = k==i ? FontWeights.SemiBold : FontWeights.Normal;
            }
            UI<Grid>("Overview").Visibility = ShowIf(i==0);
            UI<Grid>("SearchPanel").Visibility = ShowIf(i==1);
            UI<Grid>("Files").Visibility = ShowIf(i==2);
            UI<Grid>("SessionPanel").Visibility = ShowIf(i==3);
            if (i==0) {
                UI<ScrollViewer>("AiScroll").ScrollToTop();
                DrawWeek();
                if (changed) Greet("Companion");
            }
            if (i==1) { Filter(); query.Focus(); }
            if (i==3) { ResetList(); if (inboxHome!=null) ScanHistory(); }
        }
        void Notify(string text)
        {
            Txt("Message").Text = text;
            UI<Border>("Toast").Visibility = Visibility.Visible;
            notice.Stop(); notice.Start();
        }

        static Point Polar(double angle, double radius)
        {
            return new Point(57 + radius*Math.Sin(angle),57 - radius*Math.Cos(angle));
        }
        void SetupDial()
        {
            var ticks = new GeometryGroup();
            for (int k=0;k<60;k++) {
                double a = Math.PI*k/30;
                ticks.Children.Add(new LineGeometry(Polar(a,51),Polar(a,k%5==0 ? 56 : 53.5)));
            }
            UI<ShapePath>("Ticks").Data = ticks;
        }
        void DrawMeter()
        {
            bool week = meter.WeekLeft.HasValue;
            double? value = meter.WeekLeft ?? meter.FiveLeft;
            DateTime? reset = week ? meter.WeekReset : meter.FiveReset;
            string amount = value.HasValue ? value.Value.ToString("0.#")+"%" : "–";
            Txt("Amount").Text = amount;
            Txt("Amount").FontSize = amount.Length>4 ? 23 : 28;
            Txt("SmallAmount").Text = value.HasValue ? "剩余 "+amount : "Orbit";
            UI<Viewbox>("MiniDial").Visibility=ShowIf(value.HasValue);
            Txt("SmallAmount").ToolTip = value.HasValue ? (week ? "Codex 周额度" : "Codex 5 小时额度") : "暂无近一小时的额度记录";
            Txt("Period").Text = week ? "Codex 周额度" : value.HasValue ? "Codex 5 小时额度" : "Codex 额度";
            Txt("Reset").Text = reset.HasValue ? reset.Value.ToString("M 月 d 日  HH:mm")+" 重置" : "暂无近一小时的额度记录";
            Txt("Until").Visibility=ShowIf(reset.HasValue && !(week && meter.FiveLeft.HasValue));
            if (reset.HasValue) {
                var left=reset.Value-DateTime.Now;
                Txt("Until").Text="距重置 "+(left.Days>0 ? left.Days+" 天 "+left.Hours+" 小时" :
                    left.Hours>0 ? left.Hours+" 小时 "+left.Minutes+" 分钟" : Math.Max(1,(int)Math.Ceiling(left.TotalMinutes))+" 分钟");
            }
            Txt("Stamp").Text = meter.SampleTime.HasValue ? meter.SampleTime.Value.ToString("HH:mm")+" 记录" : "";
            Txt("Recent").Text = meter.RecentSessions < 0 ? "查看本地会话" :
                "近 10 分钟 · "+meter.RecentSessions+" 个会话更新";
            Txt("Recent").ToolTip = "本地 Codex 主会话，限近 7 天创建。更新数不代表进行中的任务数。";
            Txt("OtherQuota").Visibility=ShowIf(week && meter.FiveLeft.HasValue);
            if (week && meter.FiveLeft.HasValue)
                Txt("OtherQuota").Text="5 小时剩余 "+meter.FiveLeft.Value.ToString("0.#")+"%  ·  "+meter.FiveReset.Value.ToString("HH:mm")+" 重置";
            var arc = UI<ShapePath>("Arc");
            var point=UI<System.Windows.Shapes.Ellipse>("Marker");
            point.Visibility=ShowIf(value>0);
            var end=Polar(Math.PI*value.GetValueOrDefault()/50,45);
            Canvas.SetLeft(point,end.X-4);
            Canvas.SetTop(point,end.Y-4);
            arc.Data = null;
            if (value >= 100) arc.Data = new EllipseGeometry(new Point(57,57),45,45);
            else if (value > 0) {
                var part = new ArcSegment(end,new Size(45,45),0,value>50,SweepDirection.Clockwise,true);
                arc.Data = new PathGeometry(new[] { new PathFigure(Polar(0,45),new[] { part },false) });
            }
        }
        async void Go(WinItem item)
        {
            bool active = await WindowList.Activate(item);
            if (closing) return;
            if (active) { if (!pinned) Fold(); }
            else if (!compact) { Notify("未能切换窗口，请刷新后重试"); Refresh(); }
        }
        void ChooseKind(Button kind)
        {
            searchKind=kind;
            Filter();
            query.Focus();
        }
        bool SearchIncludes(string kind)
        {
            if (pairing) return kind=="SearchWindows";
            if (searchKind.Name!="SearchAll") return searchKind.Name==kind;
            return kind=="SearchWindows" || !String.IsNullOrWhiteSpace(query.Text);
        }
        Func<string,bool> SearchMatcher()
        {
            var terms=query.Text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            return text=>terms.All(t=>text.IndexOf(t,StringComparison.OrdinalIgnoreCase)>=0);
        }
        IEnumerable<SessionItem> MatchingSessions(Func<string,bool> matches)
        {
            return catalog.Where(s=>ThreadLink(s.Id)!=null && matches(NameOf(s)+" "+s.Project+" Codex 会话"+
                (inbox.Stars.ContainsKey(s.Id) ? " 收藏" : "")+(NewResult(s) ? " 未读 新结果" : "")))
                .OrderByDescending(NewResult).ThenByDescending(s=>inbox.Stars.ContainsKey(s.Id));
        }
        void MarkChoice(Button kind,bool active)
        {
            kind.Foreground=Ink(active ? "#93E2FF" : "#B9CDE2");
            kind.Background=active ? Ink("#213D55") : Brushes.Transparent;
            kind.FontWeight=active ? FontWeights.SemiBold : FontWeights.Normal;
            AutomationProperties.SetName(kind,kind.Content+(active ? "，已选中" : ""));
        }
        void Filter(bool keepSelection=false,string target=null)
        {
            if (reply!=null) return;
            string q = query.Text.Trim();
            Txt("Hint").Text=pairing ? "搜索要并排的窗口" : (string)searchKind.Tag;
            foreach (Button kind in UI<UniformGrid>("SearchKinds").Children) MarkChoice(kind,kind==searchKind);
            ShowLayouts();
            Txt("Hint").Visibility = ShowIf(query.Text.Length==0);
            Btn("Clear").Visibility = ShowIf(query.Text.Length>0);
            var pane=UI<StackPanel>("WindowRows");
            var old=keepSelection ? pane.Children.OfType<Button>().ElementAtOrDefault(selected) : null;
            object current=target ?? (old==null ? null : old.Tag);
            var hits=SearchIncludes("SearchWindows") ? WindowList.Search(windows,q) : new List<WinItem>();
            if (pairing && leftWindow!=null) hits=hits.Where(w=>w.Handle!=leftWindow.Handle).ToList();
            Fill(pane,hits,false);
            var matches=SearchMatcher();
            if (SearchIncludes("SearchTexts")) {
                LoadText();
                foreach (var entry in saved.Concat(examples).Where(x=>matches(x.Title+" 常用语 提示词"))) {
                    SnippetRow(pane,entry,true);
                }
            }
            if (SearchIncludes("SearchSessions")) {
                LoadTitles();
                foreach (var session in MatchingSessions(matches)) {
                    string name=NameOf(session);
                    string state=NewResult(session) ? "新结果" : session.State;
                    string hint=state+"   ·   "+session.Project;
                    if (session.Updated!=DateTime.MinValue) hint+="   ·   "+When(session.Updated);
                    AppendMatch(pane,session.Id,name,hint,()=>Visit(session),session);
                }
            }
            if (SearchIncludes("SearchFiles")) {
                foreach (var file in files.Where(f=>matches(Path.GetFileName(f)+" 暂存文件"))) {
                    AppendMatch(pane,file,Path.GetFileName(file),"暂存文件   ·   点击定位",()=>{
                        Page(2);
                        var fileRows=UI<StackPanel>("FileRows").Children.OfType<DockPanel>();
                        foreach (var other in fileRows) other.Background=Brushes.Transparent;
                        var row=fileRows.FirstOrDefault(r=>Equals(file,r.Tag));
                        if (row!=null) { row.BringIntoView(); row.Background=Ink("#283D56"); }
                    });
                }
            }
            var buttons=pane.Children.OfType<Button>().ToList();
            bool blank=buttons.Count==0;
            UI<StackPanel>("SearchBlank").Visibility=ShowIf(blank);
            if (blank) {
                bool all=searchKind.Name=="SearchAll" && !pairing;
                Txt("SearchMessage").Text=q.Length>0 ? "没有找到匹配项" : pairing ? "没有可选窗口" :
                    all ? "从关键词开始" : searchKind.Name=="SearchFiles" ? "暂存区为空" : "暂无可用"+searchKind.Content;
                Txt("SearchTip").Text=q.Length>0 ? "试试更短的词，或用空格分开多个关键词" :
                    pairing ? "打开两个普通窗口后再试" : all ? "也可以选一个类别，直接浏览" :
                    searchKind.Name=="SearchFiles" ? "把文件拖到面板上即可添加" : "打开对应内容后再试";
                Btn("SearchWider").Visibility=ShowIf(!pairing && !all && q.Length>0);
            }
            Txt("SearchKeys").Visibility=ShowIf(!blank);
            bool onlyWindows=pairing || searchKind.Name=="SearchWindows" || (q.Length==0 && searchKind.Name=="SearchAll");
            Txt("Matches").Text=buttons.Count+(onlyWindows ? " 个窗口" : " 个结果");
            var win=current as WinItem;
            selected=current==null ? 0 : win!=null ? Math.Max(0,hits.FindIndex(a=>a.Handle==win.Handle && a.Pid==win.Pid)) :
                Math.Max(0,buttons.FindIndex(b=>Equals(b.Tag,current)));
            if (!keepSelection) UI<ScrollViewer>("Results").ScrollToTop();
            MoveSelection(Key.None);
            if (target!=null && buttons.Count>0) {
                pane.UpdateLayout();
                buttons[selected].BringIntoView();
            }
        }
        void AppendMatch(StackPanel pane,string id,string name,string hint,Action action,SessionItem session=null)
        {
            var row=new Button { Tag=id,Height=56,Padding=new Thickness(15,0,14,0),ToolTip=name,HorizontalContentAlignment=HorizontalAlignment.Stretch };
            var line=new DockPanel();
            var icon=Symbol(session==null ? "\uE8B7" : "\uE8F2");
            if (session!=null && inbox.Stars.ContainsKey(id)) icon.Text="\uE735";
            icon.FontSize=17;
            icon.Foreground=Ink("#89D9FF");
            icon.Margin=new Thickness(0,0,15,0);
            line.Children.Add(icon);
            bool fresh=session!=null && NewResult(session);
            if (session==null) {
                row.ToolTip=id;
                var copy=SessionAction(line,"复制文件",name,"复制文件",()=>CopyBatch(false,id));
                copy.ToolTip="复制这个文件，或拖到其他窗口";
                AttachTransfer(copy,id);
            } else if (CanPreview(session)) {
                row.CommandParameter=session;
                AddPreview(line,session,name,fresh).ToolTip="在 Orbit 预览   Ctrl + Enter";
            } else {
                var arrow=Symbol("\uE76C");
                DockPanel.SetDock(arrow,Dock.Right);
                line.Children.Add(arrow);
            }
            var label=new StackPanel { VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0) };
            var title=TextLabel(name,14,"#EFF6FF");
            if (fresh) title.FontWeight=FontWeights.SemiBold;
            label.Children.Add(title);
            var note=TextLabel(hint,12,fresh ? "#94DEFF" : "#AFC4DA");
            note.Margin=new Thickness(0,3,0,0);
            label.Children.Add(note);
            line.Children.Add(label);
            row.Content=line;
            row.Click+=(sender,e)=>{ if (e.OriginalSource==row) action(); };
            AutomationProperties.SetName(row,name+"，"+hint);
            pane.Children.Add(row);
        }
        StackPanel SplitActions(WinItem item)
        {
            var controls=new StackPanel { Orientation=Orientation.Horizontal };
            foreach (bool right in new[]{false,true}) {
                string label=right ? "右半屏" : "左半屏";
                var tool=new Button { Width=37,Height=32,ToolTip=label,Margin=new Thickness(3,0,0,0),Background=Ink("#142B85C0") };
                var shape=new Grid { Width=18,Height=14 };
                shape.Children.Add(new Border { BorderBrush=Ink("#96B8D6"),CornerRadius=new CornerRadius(2),BorderThickness=new Thickness(1) });
                shape.Children.Add(new Border { HorizontalAlignment=right ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                    Background=Ink("#8CD8FF"),Margin=new Thickness(2),Width=6,CornerRadius=new CornerRadius(1) });
                tool.Content=shape;
                AutomationProperties.SetName(tool,item.App+" "+label);
                tool.Click+=async (s,e)=>{ e.Handled=true; AfterMove(await Placement.Snap(item,right)); };
                controls.Children.Add(tool);
            }
            return controls;
        }
        void AfterMove(string error)
        {
            if (closing) return;
            if (error!=null) Notify(error);
            if (page==1 && !compact) { Filter(true); query.Focus(); }
        }
        bool SearchKey(Key key,ModifierKeys modifiers)
        {
            if (key==Key.Enter && modifiers==ModifierKeys.Control) {
                var row=UI<StackPanel>("WindowRows").Children.OfType<Button>().ElementAtOrDefault(selected);
                var item=row==null ? null : row.CommandParameter as SessionItem;
                if (item!=null) PreviewReply(item,NameOf(item));
                else Notify("请选择有“预览”按钮的会话");
                return true;
            }
            if (key!=Key.Enter && key!=Key.Down && key!=Key.Up) return false;
            MoveSelection(key);
            return true;
        }
        void MoveSelection(Key key)
        {
            var rows=UI<StackPanel>("WindowRows").Children.OfType<Button>().ToArray();
            if (rows.Length==0) return;
            if (key==Key.Enter) { rows[selected].RaiseEvent(new RoutedEventArgs(Button.ClickEvent,rows[selected])); return; }
            rows[selected].Background=Brushes.Transparent;
            int diff=key==Key.Down ? 1 : key==Key.Up ? -1 : 0;
            selected=(selected+rows.Length+diff)%rows.Length;
            Txt("SearchKeys").Text=rows[selected].CommandParameter is SessionItem ? "Enter 打开    Ctrl + Enter 预览" : "↑ ↓ 选择    Enter 确认";
            rows[selected].Background=Ink("#293F57");
            if (key!=Key.None) rows[selected].BringIntoView();
        }
        static TextBlock TextLabel(string text, double size, string color)
        {
            return new TextBlock { Text=text,Foreground=Ink(color),FontSize=size,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center };
        }
        static TextBlock Symbol(string glyph)
        {
            var t = TextLabel(glyph,14,"#8CA6C1");
            t.FontFamily = new FontFamily("Segoe Fluent Icons");
            return t;
        }
        void Fill(StackPanel target, List<WinItem> items, bool overview)
        {
            target.Children.Clear();
            if (overview) {
                bool empty=items.Count==0;
                Txt("ListTitle").Text=empty ? "内置提示词" : "AI 窗口";
                if (Txt("NoWindows").Visibility!=ShowIf(empty)) UI<ScrollViewer>("AiScroll").ScrollToTop();
                Txt("NoWindows").Visibility=ShowIf(empty);
                Txt("Count").Visibility=ShowIf(!empty);
                if (empty) {
                    foreach (var item in examples) SnippetRow(target,item);
                    return;
                }
            }
            foreach (var item in items)
            {
                var row = new Button { Height = overview ? 47 : 56, HorizontalContentAlignment=HorizontalAlignment.Stretch,
                    Tag=item, ToolTip=item.Title, Padding=new Thickness(8,0,10,0) };
                int slot=overview || pairing ? -1 : Placement.Slot(item);
                string side=slot<0 ? "" : Side(Placement.CurrentLayout,slot)+"  ·  ";
                AutomationProperties.SetName(row,(pairing && !overview ? "选择窗口 " : "切换到 ")+side+item.App+" "+item.Title);
                var line = new DockPanel();
                var badge = new Border { Width=30,Height=30,CornerRadius=new CornerRadius(9),Margin=new Thickness(0,0,12,0),Background=Ink("#283445") };
                if (item.Ai=="Codex" || item.Ai=="ChatGPT") badge.Background = Ink("#E4EFF9");
                if (item.Icon!=null) {
                    var icon = new Image { Source=item.Icon,Width=23,Height=23 };
                    RenderOptions.SetBitmapScalingMode(icon,BitmapScalingMode.HighQuality);
                    badge.Child = icon;
                } else badge.Child = new TextBlock { Text=item.App.Substring(0,1).ToUpperInvariant(),HorizontalAlignment=HorizontalAlignment.Center,
                    FontWeight=FontWeights.SemiBold,Foreground=item.Ai=="Codex" || item.Ai=="ChatGPT" ? Ink("#172537") : Ink("#AEDEFF") };
                line.Children.Add(badge);
                FrameworkElement arrow = overview ? (FrameworkElement)Symbol("\uE8A7") : pairing ? (FrameworkElement)Symbol("\uE76C") : SplitActions(item);
                DockPanel.SetDock(arrow,Dock.Right);
                line.Children.Add(arrow);
                var title = new StackPanel { VerticalAlignment=VerticalAlignment.Center, Margin=new Thickness(0,0,10,0) };
                var primary = TextLabel(side+item.App,14,"#F2F6FC");
                primary.FontWeight = FontWeights.SemiBold;
                title.Children.Add(primary);
                string note;
                if (!overview || items.Count(w=>w.Ai==item.Ai)>1)
                    title.Children.Add(TextLabel(item.Title,11.5,"#AABBD0"));
                else if (clients.TryGetValue(item.Ai,out note))
                    title.Children.Add(TextLabel(note,11.5,"#A6BFD7"));
                line.Children.Add(title);
                row.Content = line;
                row.Click += (s,e)=>{ if (e.OriginalSource!=row) return; if (!overview && pairing) ChoosePair(item); else Go(item); };
                target.Children.Add(row);
            }
        }

        void ChooseFiles()
        {
            dialog = true;
            try {
                var picker = new Microsoft.Win32.OpenFileDialog { Multiselect=true,Title="添加到暂存区",CheckFileExists=true,DereferenceLinks=false };
                if (picker.ShowDialog(this)==true) AddFiles(picker.FileNames);
            } finally { dialog=false; }
        }
        void AddFiles(string[] paths)
        {
            int skipped = 0;
            foreach (string p in paths.Reverse())
            {
                if (String.IsNullOrWhiteSpace(p) || p.Length<3 || !Char.IsLetter(p[0]) || p[1]!=':' || (p[2]!='\\' && p[2]!='/') || !File.Exists(p)) { skipped++; continue; }
                previousFiles=null;
                previousPicked=null;
                files.RemoveAll(f=>String.Equals(f,p,StringComparison.OrdinalIgnoreCase));
                files.Insert(0,p);
            }
            FileRows();
            if (paths.Length>skipped) UI<ScrollViewer>("FileScroll").ScrollToTop();
            if (skipped>0) Notify("已跳过文件夹或不可用的文件");
        }
        void SelectFiles(bool all)
        {
            picked=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (all) picked.UnionWith(files);
            foreach (DockPanel row in UI<StackPanel>("FileRows").Children)
                row.Children.OfType<CheckBox>().Single().IsChecked=all;
            UpdateBatch();
        }
        void RemoveStaged(string[] paths)
        {
            if (paths.Length==0) return;
            previousFiles=files.ToArray();
            previousPicked=picked;
            var removed=new HashSet<string>(paths,StringComparer.OrdinalIgnoreCase);
            files.RemoveAll(removed.Contains);
            if (files.Count==0) picked=null;
            else if (picked!=null) picked=new HashSet<string>(files.Where(picked.Contains),StringComparer.OrdinalIgnoreCase);
            FileRows();
        }
        static string FileSize(long bytes)
        {
            if (bytes<1024) return bytes+" B";
            if (bytes<1048576) return (bytes/1024d).ToString("0.#")+" KB";
            if (bytes<1073741824) return (bytes/1048576d).ToString("0.#")+" MB";
            return (bytes/1073741824d).ToString("0.##")+" GB";
        }
        void UpdateBatch()
        {
            int count=picked==null ? files.Count : picked.Count;
            bool all=count==files.Count, any=count>0;
            Txt("FileCount").Text=files.Count==0 ? "已暂存 0 个文件" : "已选 "+count+" / "+files.Count+" 项";
            Btn("FileSelectAll").Content=all ? "取消全选" : "全选";
            Btn("RemoveAll").Content=all ? "清空列表" : "移除所选";
            Btn("RemoveAll").IsEnabled=Btn("AllFiles").IsEnabled=Btn("AllPaths").IsEnabled=any;
            Btn("AllFiles").Content=any ? "拖出 / 复制 "+count+" 项" : "复制文件";
            Btn("AllFiles").Background=Ink(any ? "#91E3FF" : "#32475C");
            Btn("AllFiles").Foreground=Ink(any ? "#0C233B" : "#E6F3FF");
            var hint=Txt("FileHint");
            hint.HorizontalAlignment=files.Count==0 ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            if (files.Count==0) { hint.Text="临时截图会在退出时清除"; return; }
            if (!any) { hint.Text="请先勾选文件"; return; }
            long size=0;
            foreach (DockPanel row in UI<StackPanel>("FileRows").Children) {
                if (picked!=null && !picked.Contains((string)row.Tag)) continue;
                if (row.DataContext==null) { hint.Text="部分文件不可用"; return; }
                size+=(long)row.DataContext;
            }
            hint.Text="共 "+FileSize(size);
        }
        void FileRows()
        {
            ClearUnused();
            Txt("StashTitle").Text = "暂存"+(files.Count==0 ? "" : " "+files.Count);
            UI<StackPanel>("BatchTools").Visibility=ShowIf(files.Count>0);
            UI<StackPanel>("FileTip").Visibility=ShowIf(files.Count==0);
            Btn("FileSelectAll").Visibility=Btn("RemoveAll").Visibility=ShowIf(files.Count>0);
            Btn("Undo").Visibility = ShowIf(previousFiles!=null);
            var rows = UI<StackPanel>("FileRows");
            rows.Children.Clear();
            var duplicates=new HashSet<string>(files.GroupBy(f=>Path.GetFileName(f),StringComparer.OrdinalIgnoreCase)
                .Where(g=>g.Count()>1).Select(g=>g.Key),StringComparer.OrdinalIgnoreCase);
            foreach (string file in files)
            {
                string name=Path.GetFileName(file);
                var row=new DockPanel { Tag=file,Height=55,Margin=new Thickness(0,0,2,0) };
                string folder=duplicates.Contains(name) ? Path.GetFileName(Path.GetDirectoryName(file)) : "";
                string label=folder.Length==0 ? name : name+"，"+folder;
                var check=new CheckBox { Style=(Style)root.FindResource("FileCheck"),IsChecked=picked==null || picked.Contains(file) };
                AutomationProperties.SetName(check,"选择 "+label);
                RoutedEventHandler toggle=delegate {
                    if (picked==null) picked=new HashSet<string>(files,StringComparer.OrdinalIgnoreCase);
                    if (check.IsChecked==true ? picked.Add(file) : picked.Remove(file)) UpdateBatch();
                };
                check.Checked+=toggle; check.Unchecked+=toggle;
                row.Children.Add(check);
                var remove = new Button { Content="\uE711", Style=(Style)root.FindResource("Symbol"), ToolTip="从列表移除" };
                AutomationProperties.SetName(remove,"移除 "+label);
                remove.Click += delegate { RemoveStaged(new[]{file}); };
                DockPanel.SetDock(remove,Dock.Right);
                row.Children.Add(remove);
                BitmapSource preview;
                bool screenshot=previews.TryGetValue(file,out preview);
                var badge=new Border { Width=44,Height=34,CornerRadius=new CornerRadius(8),Background=Ink("#203951"),Margin=new Thickness(4,0,12,0) };
                string ext=Path.GetExtension(file).TrimStart('.').ToUpperInvariant();
                if (screenshot) badge.Child=new Image { Source=preview,Stretch=Stretch.Uniform };
                else if (ext.Length>0 && ext.Length<=5) badge.Child=new TextBlock { Text=ext,FontSize=10.5,FontWeight=FontWeights.SemiBold,
                    Foreground=Ink("#A4DEFF"),VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center };
                else { var symbol=Symbol("\uE8A5"); symbol.HorizontalAlignment=HorizontalAlignment.Center; badge.Child=symbol; }
                row.Children.Add(badge);
                var drag = new StackPanel { Background=Brushes.Transparent,VerticalAlignment=VerticalAlignment.Center,Cursor=Cursors.Hand,ToolTip="单独拖出这个文件\n"+file };
                long? bytes=null;
                try { bytes=new FileInfo(file).Length; }
                catch (IOException) {} catch (UnauthorizedAccessException) {}
                row.DataContext=bytes;
                var note=bytes.HasValue ? FileSize(bytes.Value) : "文件不可用";
                if (screenshot) note+="   ·   临时截图";
                else if (folder.Length>0) note+="   ·   "+folder;
                drag.Children.Add(TextLabel(name,14,"#F2F7FF"));
                var detail=TextLabel(note,12,bytes.HasValue ? "#ACBFD6" : "#FFCF93");
                detail.Margin=new Thickness(0,3,0,0);
                drag.Children.Add(detail);
                AttachTransfer(drag,file);
                row.Children.Add(drag);
                rows.Children.Add(row);
            }
            UpdateBatch();
        }
    }
}
