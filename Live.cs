using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Threading;

namespace Orbit
{
    sealed partial class Assistant
    {
        readonly DispatcherTimer pulse = new DispatcherTimer();
        FileSystemWatcher watcher;
        int queued;
        bool again, fullPending;
        DateTime lastPulse;
        Dictionary<string,string> clients=new Dictionary<string,string>();

        void Watch()
        {
            var dir=Path.Combine(Meter.Home(),"sessions");
            if (watcher!=null && watcher.Path==dir && watcher.EnableRaisingEvents && Directory.Exists(dir)) return;
            StopWatching();
            if (!Directory.Exists(dir)) return;
            try {
                watcher=new FileSystemWatcher(dir,"rollout-*.jsonl") {
                    IncludeSubdirectories=true,NotifyFilter=NotifyFilters.LastWrite|NotifyFilters.FileName|NotifyFilters.Size
                };
                watcher.Changed+=OnWrite;
                watcher.Created+=OnWrite;
                watcher.Renamed+=OnWrite;
                watcher.Deleted+=OnWrite;
                watcher.Error+=(s,e)=>Dispatcher.BeginInvoke((Action)delegate {
                    if (s==watcher) { StopWatching(); if (IsVisible || following) Fetch(false); }
                });
                watcher.EnableRaisingEvents=true;
            } catch (IOException) { StopWatching(); }
              catch (UnauthorizedAccessException) { StopWatching(); }
              catch (ArgumentException) { StopWatching(); }
              catch (System.ComponentModel.Win32Exception) { StopWatching(); }
        }
        void StopWatching()
        {
            pulse.Stop();
            if (watcher!=null) { watcher.Dispose(); watcher=null; }
        }
        void OnWrite(object sender,FileSystemEventArgs e)
        {
            if (Interlocked.Exchange(ref queued,1)!=0) return;
            Dispatcher.BeginInvoke((Action)delegate {
                Interlocked.Exchange(ref queued,0);
                if (closing || (!IsVisible && !following) || watcher!=sender || pulse.IsEnabled) return;
                // First event is fast. Cap repeated reads while a client is streaming.
                double elapsed=(DateTime.UtcNow-lastPulse).TotalMilliseconds;
                pulse.Interval=TimeSpan.FromMilliseconds(Math.Max(85,Math.Min(800,800-elapsed)));
                pulse.Start();
            });
        }
        void Refresh() { Fetch(true); }

        async void Fetch(bool full)
        {
            if (closing || (!IsVisible && !following)) return;
            full &= IsVisible;
            if (busy) { again=true; fullPending|=full; return; }
            busy=true;
            try {
                StartInbox();
                if (full || following) Watch();
                if (!full) lastPulse=DateTime.UtcNow;
                var next=await Task.Run(()=>new { Data=Meter.Read(), Items=full ? WindowList.Read() : null,
                    Clients=full ? ClientActivity.Read() : null });
                if (closing || (!IsVisible && !following)) return;
                var prior=meter;
                meter=next.Data;
                if (full && IsVisible) {
                    bool changed=!clients.SequenceEqual(next.Clients) ||
                        !windows.Select(w=>new {w.Handle,w.Pid,w.Title,w.App,w.Icon}).SequenceEqual(next.Items.Select(w=>new {w.Handle,w.Pid,w.Title,w.App,w.Icon}));
                    clients=next.Clients;
                    windows=next.Items;
                    if (changed || UI<StackPanel>("AiList").Children.Count==0) {
                        var ai=windows.Where(w=>w.Ai!=null).OrderBy(w=>w.Ai=="Codex" ? 0 : w.Ai=="Claude" ? 1 : w.Ai=="Gemini" ? 2 : 3).ThenBy(w=>w.Ai).ToList();
                        Txt("Count").Text=ai.Count.ToString();
                        Fill(UI<StackPanel>("AiList"),ai,true);
                    }
                }
                DrawMeter();
                bool refreshRows=full || !prior.Sessions.Select(s=>new { s.Id,s.Project,s.State,s.Completed,s.Started,Minute=s.Updated.Ticks/TimeSpan.TicksPerMinute })
                    .SequenceEqual(meter.Sessions.Select(s=>new { s.Id,s.Project,s.State,s.Completed,s.Started,Minute=s.Updated.Ticks/TimeSpan.TicksPerMinute }));
                RebuildCatalog();
                UpdateInbox(refreshRows);
                if (IsVisible && lastHistory==DateTime.MinValue) ScanHistory();
                if (!compact && page==1 && full && !SearchIncludes("SearchSessions")) Filter(true);
                if (!compact && page!=3 && reply==null && meter.Sessions.Any(s=>NewResult(s) && !prior.Sessions.Any(t=>Receipt(t)==Receipt(s))))
                    Notify("Codex 有新结果，点「会话」查看");
            } catch (Exception) { if (!closing && !compact) Notify("本地记录刷新失败，稍后将重试"); }
            finally {
                busy=false;
                if (again && !closing) {
                    bool all=fullPending;
                    again=fullPending=false;
                    Fetch(all);
                }
            }
        }
    }
}
