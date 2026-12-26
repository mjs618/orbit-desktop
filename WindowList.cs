using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Orbit
{
    internal sealed class WinItem
    {
        public IntPtr Handle;
        public string Title, App, Ai;
        public ImageSource Icon;
        internal uint Pid;
    }

    internal static class WindowList
    {
        delegate bool Visit(IntPtr h, IntPtr arg);
        [DllImport("user32")] static extern bool EnumWindows(Visit visit, IntPtr arg);
        [DllImport("user32")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32")] static extern IntPtr GetWindow(IntPtr h, int which);
        [DllImport("user32")] static extern int GetWindowLongW(IntPtr h, int index);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder text, int max);
        [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] static extern bool ShowWindowAsync(IntPtr h, int cmd);
        [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int value, int length);
        [DllImport("kernel32")] static extern uint GetCurrentProcessId();
        [DllImport("kernel32")] static extern IntPtr OpenProcess(int access, bool inherit, uint pid);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32", CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder path, ref int length);
        [DllImport("user32")] static extern IntPtr SendMessageTimeoutW(IntPtr h, int msg, IntPtr wp, IntPtr lp, int flags, int timeout, out IntPtr result);
        [DllImport("user32")] static extern IntPtr GetClassLongPtrW(IntPtr h, int field);
        [DllImport("user32")] static extern IntPtr GetClassLongW(IntPtr h, int field);

        static readonly uint Self = GetCurrentProcessId();
        internal static Func<uint,bool> IncludeProcess=pid=>true;
        static readonly Dictionary<string,string> Clients = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase)
        {
            {"Codex","Codex"}, {"ChatGPT","ChatGPT"}, {"Claude","Claude"}, {"Gemini","Gemini"},
            {"Antigravity","Antigravity"}, {"Cursor","Cursor"}, {"WindSurf","Windsurf"},
            {"WorkBuddy-app","WorkBuddy"}, {"Cherry Studio","Cherry Studio"}, {"DeepSeek","DeepSeek"}
        };
        static readonly Dictionary<string,string[]> Aliases = new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase)
        {
            {"文件资源管理器",new[]{"资源管理器","文件夹","explorer"}},
            {"Chrome",new[]{"浏览器","谷歌浏览器","谷歌"}},
            {"Edge",new[]{"浏览器","微软浏览器","msedge"}},
            {"Firefox",new[]{"浏览器","火狐浏览器","火狐"}},
            {"微信",new[]{"wechat","weixin","wx"}},
            {"Notepad",new[]{"记事本"}}, {"VS Code",new[]{"vscode","代码编辑器"}}
        };

        static int Rank(string field, string term)
        {
            int start=(field ?? "").IndexOf(term,StringComparison.OrdinalIgnoreCase);
            if (start<0) return -1;
            if (start>0) return 1;
            return field.Length==term.Length ? 3 : 2;
        }

        static int Score(WinItem w,string query,string[] terms)
        {
            string[] aliases;
            Aliases.TryGetValue(w.App ?? "",out aliases);
            int score=0;
            foreach (string term in terms) {
                int best=Math.Max(Rank(w.App,term),Rank(w.Title,term));
                if (aliases!=null)
                    foreach (string alias in aliases) best=Math.Max(best,Rank(alias,term));
                if (best<0) return -1;
                score+=best;
            }
            // A phrase in the original order outranks its words scattered across both fields.
            int phrase=Math.Max(Rank(w.App,query),Rank(w.Title,query));
            return terms.Length==1 ? score : score+Math.Max(0,phrase)*3*terms.Length;
        }

        public static List<WinItem> Search(List<WinItem> windows, string query)
        {
            if (String.IsNullOrWhiteSpace(query)) return windows;
            string[] terms=query.Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
            string phrase=String.Join(" ",terms);
            return windows.Select(w=>new { Item=w, Score=Score(w,phrase,terms) })
                .Where(hit=>hit.Score>0).OrderByDescending(hit=>hit.Score).Select(hit=>hit.Item).ToList();
        }

        static bool Switchable(IntPtr h, out uint pid)
        {
            int cloaked;
            if (GetWindowThreadProcessId(h, out pid) == 0 || pid == Self || !IsWindowVisible(h)) return false;
            int style = GetWindowLongW(h, -20);
            const int ToolWindow = 0x80, NoActivate = 0x08000000, AppWindow = 0x40000;
            if ((style & (ToolWindow | NoActivate)) != 0) return false;
            if ((style & AppWindow) == 0 && GetWindow(h, 4) != IntPtr.Zero) return false;
            return DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked == 0;
        }

        static string AppName(uint pid,StringBuilder path)
        {
            IntPtr process = OpenProcess(0x1000, false, pid);
            if (process == IntPtr.Zero) return null;
            try
            {
                int n = path.Capacity;
                path.Clear();
                if (!QueryFullProcessImageName(process, 0, path, ref n)) return null;
                var file = path.ToString();
                var name = Path.GetFileNameWithoutExtension(file);
                if (name.Equals("ChatGPT", StringComparison.OrdinalIgnoreCase) &&
                    file.IndexOf(@"\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) >= 0) return "Codex";
                switch (name.ToLowerInvariant())
                {
                    case "explorer": return "文件资源管理器";
                    case "chrome": return "Chrome";
                    case "msedge": return "Edge";
                    case "weixin": case "wechat": return "微信";
                    case "code": return "VS Code";
                    case "textinputhost": case "shellexperiencehost": case "startmenuexperiencehost": return null;
                    default: return name;
                }
            }
            finally { CloseHandle(process); }
        }

        // Share only frozen images across workers. Publish a fresh snapshot to drop closed windows.
        static volatile Dictionary<Tuple<IntPtr,uint,IntPtr>,ImageSource> icons = new Dictionary<Tuple<IntPtr,uint,IntPtr>,ImageSource>();

        static ImageSource WindowIcon(IntPtr h,uint pid,Dictionary<Tuple<IntPtr,uint,IntPtr>,ImageSource> next)
        {
            // WM_GETICON returns a borrowed handle. Never wait for an unresponsive app.
            IntPtr icon;
            if (SendMessageTimeoutW(h, 0x7f, new IntPtr(1), IntPtr.Zero, 2, 15, out icon) == IntPtr.Zero) return null;
            if (icon == IntPtr.Zero) icon = IntPtr.Size == 8 ? GetClassLongPtrW(h, -14) : GetClassLongW(h, -14);
            if (icon == IntPtr.Zero && (SendMessageTimeoutW(h, 0x7f, new IntPtr(2), IntPtr.Zero, 2, 15, out icon) == IntPtr.Zero ||
                icon == IntPtr.Zero)) return null;
            try
            {
                ImageSource image;
                var key=Tuple.Create(h,pid,icon);
                if (!icons.TryGetValue(key,out image)) {
                    image=Imaging.CreateBitmapSourceFromHIcon(icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
                    image.Freeze();
                }
                if (next.Count<256) next[key]=image;
                return image;
            }
            catch (ArgumentException) { return null; }
            catch (System.ComponentModel.Win32Exception) { return null; }
            catch (COMException) { return null; }
        }

        public static List<WinItem> Read()
        {
            var windows = new List<WinItem>();
            var title = new StringBuilder(512);
            var path = new StringBuilder(2048);
            var next = new Dictionary<Tuple<IntPtr,uint,IntPtr>,ImageSource>();
            EnumWindows(delegate(IntPtr h, IntPtr arg)
            {
                uint pid;
                if (!Switchable(h, out pid) || !IncludeProcess(pid) || GetWindowText(h, title, title.Capacity) <= 0) return true;
                string app = AppName(pid,path), ai, text=title.ToString();
                if (String.IsNullOrEmpty(app) || String.IsNullOrWhiteSpace(text)) return true;
                Clients.TryGetValue(app, out ai);
                windows.Add(new WinItem { Handle=h, Pid=pid, Title=text, App=ai ?? app, Ai=ai, Icon=WindowIcon(h,pid,next) });
                return true;
            }, IntPtr.Zero);
            icons=next;
            return windows;
        }

        public static async Task<bool> Activate(WinItem item)
        {
            uint pid;
            if (item == null || !Switchable(item.Handle, out pid) || pid != item.Pid) return false;
            if (IsIconic(item.Handle)) ShowWindowAsync(item.Handle, 9);
            SetForegroundWindow(item.Handle);
            // Restoring an iconic window can finish after the foreground request returns.
            for (int i=0; i<12; i++) {
                if (GetForegroundWindow()==item.Handle && !IsIconic(item.Handle)) return true;
                await Task.Delay(50);
            }
            return false;
        }
    }
}
