using System;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace CommTool
{
    public class LogEntry
    {
        public string Time { get; set; }
        public string Dir { get; set; }
        public string Text { get; set; }

        public LogEntry(string dir, string text)
        {
            Dir = dir;
            Text = text;
            Time = DateTime.Now.ToString("HH:mm:ss.fff");
        }
    }

    /// <summary>一行日志：时间灰、方向着色、内容正文，颜色跟随主题。</summary>
    public class LogLine : System.Windows.Controls.TextBlock
    {
        public LogLine()
        {
            FontFamily = Ui.Mono;
            FontSize = 11.5;
            TextWrapping = TextWrapping.Wrap;
            LineHeight = 18;
            Margin = new Thickness(0);
            DataContextChanged += (s, e) => Build();
        }

        void Build()
        {
            Inlines.Clear();
            var it = DataContext as LogEntry;
            if (it == null) return;

            var t = new Run("[" + it.Time + "] ");
            t.SetResourceReference(TextElement.ForegroundProperty, Theme.KMuted);

            var d = new Run(it.Dir + "  ");
            d.FontWeight = FontWeights.SemiBold;
            var key = Theme.KSys;
            if (it.Dir == "TX") key = Theme.KTx;
            else if (it.Dir == "RX") key = Theme.KRx;
            d.SetResourceReference(TextElement.ForegroundProperty, key);

            var c = new Run(it.Text);
            c.SetResourceReference(TextElement.ForegroundProperty, Theme.KText);

            Inlines.Add(t);
            Inlines.Add(d);
            Inlines.Add(c);
        }
    }
}
