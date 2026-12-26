using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Orbit
{
    sealed partial class Assistant
    {
        readonly Dictionary<string,BitmapSource> previews=new Dictionary<string,BitmapSource>(StringComparer.OrdinalIgnoreCase);
        bool pasting,closeAfterPaste;

        async void Paste()
        {
            if (pasting) return;
            try {
                if (Clipboard.ContainsFileDropList()) AddFiles(Clipboard.GetFileDropList().Cast<string>().ToArray());
                else if (Clipboard.ContainsImage()) await StageImage(Clipboard.GetImage());
                else Notify("请先复制图片或本地文件");
            } catch (Exception) { Notify("无法读取剪贴板，请重新复制"); }
        }

        async Task StageImage(BitmapSource source)
        {
            if (pasting) return;
            if (source==null || source.PixelHeight<1 || source.PixelWidth<1 ||
                (long)source.PixelHeight*source.PixelWidth>24000000 || source.PixelWidth>32768 || source.PixelHeight>32768) {
                Notify("无法暂存此图片，请选择 2400 万像素以内的截图");
                return;
            }
            pasting=true;
            Btn("Paste").IsEnabled=false;
            string file=null;
            bool created=false;
            try {
                var frame=BitmapFrame.Create(source);
                frame.Freeze();
                file=Path.Combine(Path.GetTempPath(),"Orbit-"+Guid.NewGuid().ToString("N"),"截图 "+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".png");
                BitmapSource thumbnail=await Task.Run(()=>{
                    var encoder=new PngBitmapEncoder();
                    encoder.Frames.Add(frame);
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    using (var stream=new FileStream(file,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                        created=true;
                        encoder.Save(stream);
                    }
                    var image=new BitmapImage();
                    using (var stream=File.OpenRead(file)) {
                        image.BeginInit();
                        image.CacheOption=BitmapCacheOption.OnLoad;
                        if (frame.PixelWidth>=frame.PixelHeight) image.DecodePixelWidth=Math.Min(100,frame.PixelWidth);
                        else image.DecodePixelHeight=Math.Min(100,frame.PixelHeight);
                        image.StreamSource=stream;
                        image.EndInit();
                        image.Freeze();
                    }
                    return image;
                });
                previews[file]=thumbnail;
                AddFiles(new[]{file});
            } catch (Exception) {
                if (created) RemoveScreenshot(file);
                Notify("暂存截图失败，请检查图片和临时空间");
            } finally {
                pasting=false;
                Btn("Paste").IsEnabled=true;
                if (closeAfterPaste) Close();
            }
        }

        void RemoveScreenshot(string path)
        {
            try {
                File.Delete(path);
                Directory.Delete(Path.GetDirectoryName(path),false);
            } catch (IOException) {} catch (UnauthorizedAccessException) {}
            previews.Remove(path);
        }
        void ClearUnused()
        {
            foreach (var file in previews.Keys.ToArray())
                if (closing || (!files.Contains(file) && (previousFiles==null || !previousFiles.Contains(file))))
                    RemoveScreenshot(file);
        }
    }
}
