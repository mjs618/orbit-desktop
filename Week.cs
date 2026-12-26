using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Orbit
{
    sealed partial class Assistant
    {
        bool showWeek;
        string chartKey;
        DateTime? dayFilter;

        void OpenDay(DateTime? day)
        {
            scope=0;
            dayFilter=day;
            Box("SessionQuery").Clear();
            Page(3);
        }
        void ClearDay()
        {
            dayFilter=null;
            ResetList();
        }

        void DrawWeek()
        {
            bool quota=meter.FiveLeft.HasValue || meter.WeekLeft.HasValue;
            int total=catalog.Count(s=>s.Updated!=DateTime.MinValue);
            if (!quota) {
                Txt("SmallAmount").Text=total>0 ? total+" 个会话" : "Orbit";
                Txt("SmallAmount").ToolTip="近 7 天的 Codex 主会话 · 暂无近一小时额度记录";
            }
            if (compact || page!=0) return;
            UI<Grid>("QuotaPanel").Visibility=ShowIf(quota && !showWeek);
            UI<Grid>("WeekPanel").Visibility=ShowIf(quota ? showWeek : total>0);
            Btn("ShowQuota").Visibility=ShowIf(quota);
            Txt("QuotaNote").Visibility=ShowIf(!quota);
            if (quota && !showWeek) return;
            var today=DateTime.Today;
            var days=Enumerable.Range(0,7).Select(n=>today.AddDays(n-6)).ToArray();
            var counts=days.Select(day=>catalog.Count(s=>s.Updated.Date==day)).ToArray();
            string key=today.Ticks+"|"+String.Join(",",counts)+"|"+archive.HistoryPartial;
            if (chartKey==key) return;
            chartKey=key;
            string scopeNote=archive.HistoryPartial ? "部分记录 · 按更新日" : "按最后更新日";
            Txt("WeekCount").Text=total.ToString();
            Txt("WeekScope").Text=scopeNote;
            var bars=UI<UniformGrid>("WeekBars");
            bars.Children.Clear();
            int max=Math.Max(1,counts.Max());
            for (int i=0;i<7;i++) {
                var day=days[i];
                int count=counts[i];
                string note=day.ToString("M 月 d 日")+" 最后更新 · "+count+" 个会话";
                var button=new Button { Tag=day,ToolTip=note,IsEnabled=count>0,VerticalContentAlignment=VerticalAlignment.Bottom };
                AutomationProperties.SetName(button,note);
                ToolTipService.SetShowOnDisabled(button,true);
                var bar=new StackPanel { Height=88,VerticalAlignment=VerticalAlignment.Bottom };
                var column=new StackPanel { VerticalAlignment=VerticalAlignment.Bottom };
                var value=TextLabel(count==0 ? "" : count.ToString(),11.5,day==today ? "#ACF1FF" : "#C6D9EB");
                value.HorizontalAlignment=HorizontalAlignment.Center;
                column.Children.Add(value);
                var stem=new Border { CornerRadius=new CornerRadius(5),Width=17,
                    Height=count==0 ? 2 : Math.Max(5,46.0*count/max),Margin=new Thickness(0,4,0,0),
                    Background=count==0 ? Ink("#465970") : day==today ? (Brush)root.FindResource("Blue") :
                        new LinearGradientBrush(Color.FromRgb(112,196,250),Color.FromRgb(61,111,177),90) };
                column.Children.Add(stem);
                if (count>0) {
                    stem.RenderTransformOrigin=new Point(.5,1);
                    var grow=new ScaleTransform();
                    stem.RenderTransform=grow;
                    stem.IsVisibleChanged+=delegate {
                        if (stem.IsVisible && SystemParameters.ClientAreaAnimation)
                            grow.BeginAnimation(ScaleTransform.ScaleYProperty,Ease(.25,1,270));
                    };
                    button.MouseEnter+=delegate { Txt("WeekScope").Text=day.ToString("M/d")+" 更新 "+count+" 个"; };
                    button.MouseLeave+=delegate { Txt("WeekScope").Text=scopeNote; };
                }
                bar.Children.Add(new Grid { Height=66,Children={column} });
                var label=TextLabel(day==today ? "今" : day.Day.ToString(),11.5,day==today ? "#92E3FF" : "#A2B9CD");
                label.Margin=new Thickness(0,5,0,0); label.HorizontalAlignment=HorizontalAlignment.Center;
                bar.Children.Add(label);
                button.Content=bar;
                button.Click+=delegate { OpenDay(day); };
                bars.Children.Add(button);
            }
        }
    }
}
