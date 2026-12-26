using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace Orbit
{
    internal static class ClientActivity
    {
        static readonly Regex GeminiFile = new Regex(@"^session-[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}-[0-9]{2}-[0-9a-f]{8}\.jsonl$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        internal static string Profile=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        public static Dictionary<string,string> Read()
        {
            return Read(Profile,DateTime.UtcNow);
        }

        internal static Dictionary<string,string> Read(string home,DateTime now)
        {
            var result=new Dictionary<string,string>();
            if (String.IsNullOrEmpty(home)) return result;
            foreach (bool gemini in new[] { false,true }) {
                try {
                    var root=new DirectoryInfo(Path.Combine(home,gemini ? ".gemini" : ".claude"));
                    if (!root.Exists || root.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    var projects=new DirectoryInfo(Path.Combine(root.FullName,gemini ? "tmp" : "projects"));
                    if (!projects.Exists || projects.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                    int count=Count(projects,gemini,now);
                    if (count>0) result[gemini ? "Gemini" : "Claude"]=
                        (gemini ? "Gemini CLI" : "Claude Code")+" · 近 1 小时 "+count+" 份记录更新";
                } catch (IOException) {} catch (UnauthorizedAccessException) {}
            }
            return result;
        }

        static int Count(DirectoryInfo projects,bool gemini,DateTime now)
        {
            // Drop an incomplete count instead of reporting a partial result on large profiles.
            int dirs=0,files=0,count=0;
            var since=now.AddHours(-1);
            foreach (var project in projects.EnumerateDirectories()) {
                if (++dirs>256) return 0;
                if (project.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                var folder=gemini ? new DirectoryInfo(Path.Combine(project.FullName,"chats")) : project;
                if (!folder.Exists || folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                foreach (var file in folder.EnumerateFiles("*.jsonl")) {
                    if (++files>8192) return 0;
                    if (file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Length==0 ||
                        file.LastWriteTimeUtc<since || file.LastWriteTimeUtc>now) continue;
                    Guid id;
                    if (gemini ? GeminiFile.IsMatch(file.Name) :
                        Guid.TryParseExact(Path.GetFileNameWithoutExtension(file.Name),"D",out id) && id!=Guid.Empty) count++;
                }
            }
            return count;
        }
    }
}
