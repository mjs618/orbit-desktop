using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Orbit
{
    internal static class TitleIndex
    {
        const int MaxBytes=4*1024*1024, MaxTitle=116;
        static readonly Encoding Utf8=new UTF8Encoding(false,true);

        static string Clean(string text)
        {
            var name=new StringBuilder(MaxTitle);
            for (int i=0;i<text.Length && name.Length<MaxTitle;) {
                int width=Char.IsSurrogatePair(text,i) ? 2 : 1;
                var kind=CharUnicodeInfo.GetUnicodeCategory(text,i);
                if (kind!=UnicodeCategory.Control && kind!=UnicodeCategory.Format && kind!=UnicodeCategory.Surrogate &&
                    kind!=UnicodeCategory.LineSeparator && kind!=UnicodeCategory.ParagraphSeparator &&
                    (name.Length!=0 || !Char.IsWhiteSpace(text,i))) {
                    if (name.Length+width>MaxTitle) break;
                    name.Append(text,i,width);
                }
                i+=width;
            }
            return name.ToString().TrimEnd();
        }

        internal static Dictionary<string,string> Read(string home)
        {
            var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            if (String.IsNullOrWhiteSpace(home)) return result;
            byte[] bytes;
            int start;
            try {
                var path=Path.Combine(home,"session_index.jsonl");
                using (var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                using (var reader=new BinaryReader(file)) {
                    long length=file.Length;
                    int count=(int)Math.Min(length,MaxBytes);
                    start=0;
                    if (length>count) {
                        file.Position=length-count-1;
                        int previous=file.ReadByte();
                        if (previous!=10 && previous!=13) start=-1;
                    }
                    bytes=reader.ReadBytes(count);
                }
            } catch (IOException) { return result; }
              catch (UnauthorizedAccessException) { return result; }
              catch (ArgumentException) { return result; }
              catch (NotSupportedException) { return result; }
              catch (System.Security.SecurityException) { return result; }

            var json=new JavaScriptSerializer { MaxJsonLength=MaxBytes,RecursionLimit=16 };
            if (start==0 && bytes.Length>=3 && bytes[0]==0xef && bytes[1]==0xbb && bytes[2]==0xbf) start=3;
            for (int end=0;end<=bytes.Length;end++) {
                if (end<bytes.Length && bytes[end]!=10 && bytes[end]!=13) continue;
                int offset=start;
                start=end+1;
                if (offset<0 || end-offset<36) continue;
                try {
                    var line=Utf8.GetString(bytes,offset,end-offset).Trim();
                    if (line.Length<36 || line[0]!='{' || line[line.Length-1]!='}') continue;
                    var row=json.DeserializeObject(line) as Dictionary<string,object>;
                    object key,title;
                    Guid id;
                    if (row==null || !row.TryGetValue("id",out key) || !row.TryGetValue("thread_name",out title) ||
                        !(title is string) || !(key is string) || ((string)key).Length!=36 ||
                        !Guid.TryParseExact((string)key,"D",out id) || id==Guid.Empty) continue;
                    var name=Clean((string)title);
                    if (name.Length!=0) result[id.ToString("D")]=name;
                } catch (ArgumentException) {} catch (InvalidOperationException) {} catch (FormatException) {} catch (OverflowException) {}
            }
            return result;
        }
    }
}
