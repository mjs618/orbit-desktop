using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Orbit;

class ReadBench
{
    internal static void Run()
    {
        var last = WindowList.Read();
        long same=0, total=0;
        var samples=new List<double>();
        for (int i=0;i<21;i++) {
            var watch=Stopwatch.StartNew();
            var now=WindowList.Read();
            samples.Add(watch.Elapsed.TotalMilliseconds);
            foreach (var w in now.Where(a=>a.Icon!=null)) {
                total++;
                if (last.Any(a=>a.Handle==w.Handle && a.Pid==w.Pid && a.Icon==w.Icon)) same++;
            }
            last=now;
        }
        samples.Sort();
        Console.WriteLine("windows={0} median_ms={1:F2} p95_ms={2:F2} reused={3}/{4}",
            last.Count,samples[10],samples[19],same,total);
    }
}
