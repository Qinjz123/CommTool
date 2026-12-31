using System;
using System.Windows;
using System.Windows.Media;

namespace CommTool
{
    /// <summary>深色 / 浅色两套主题，运行时整表替换，界面全部走 DynamicResource。</summary>
    static class Theme
    {
        public const string KPage = "c.Page";
        public const string KSurface = "c.Surface";
        public const string KSurface2 = "c.Surface2";
        public const string KLine = "c.Line";
        public const string KText = "c.Text";
        public const string KMuted = "c.Muted";
        public const string KAccent = "c.Accent";
        public const string KAccentSoft = "c.AccentSoft";
        public const string KAccentLine = "c.AccentLine";
        public const string KAccentText = "c.AccentText";
        public const string KLog = "c.Log";
        public const string KRx = "c.Rx";
        public const string KTx = "c.Tx";
        public const string KSys = "c.Sys";
        public const string KHover = "c.Hover";
        /// <summary>浅色底上的悬停底色：KHover 是纯白，在白卡片上看不出来，单列一个淡灰</summary>
        public const string KHoverSoft = "c.HoverSoft";
        /// <summary>成功（连接通过）</summary>
        public const string KOk = "c.Ok";
        public const string KOkSoft = "c.OkSoft";
        /// <summary>失败 / 必填未填</summary>
        public const string KWarn = "c.Warn";
        public const string KWarnSoft = "c.WarnSoft";
        /// <summary>滚动条滑块 / 悬停色</summary>
        public const string KScroll = "c.Scroll";
        public const string KScrollHover = "c.ScrollHover";
        /// <summary>JSON 树里各类型的取值色</summary>
        public const string KJsonStr = "c.JsonStr";
        public const string KJsonNum = "c.JsonNum";
        public const string KJsonBool = "c.JsonBool";
        public const string KJsonNull = "c.JsonNull";

        static readonly string[] Keys = new string[] {
            KPage, KSurface, KSurface2, KLine, KText, KMuted, KAccent, KAccentSoft,
            KAccentLine, KAccentText, KLog, KRx, KTx, KSys, KHover, KHoverSoft,
            KOk, KOkSoft, KWarn, KWarnSoft,
            KScroll, KScrollHover,
            KJsonStr, KJsonNum, KJsonBool, KJsonNull
        };
        public static bool IsDark { get; private set; }
        public static event Action Changed;

        public static void Apply(bool dark)
        {
            IsDark = dark;
            var r = Application.Current.Resources;
            if (dark)
            {
                Set(r, KPage, "#0B1420"); Set(r, KSurface, "#111F2C"); Set(r, KSurface2, "#162736");
                Set(r, KLine, "#263B4B"); Set(r, KText, "#E8F1F7"); Set(r, KMuted, "#90A7B6");
                Set(r, KAccent, "#2DD4BF"); Set(r, KAccentSoft, "#15332F"); Set(r, KAccentLine, "#3A7F79");
                Set(r, KAccentText, "#05231E"); Set(r, KLog, "#0A1723");
                Set(r, KRx, "#2DD4BF"); Set(r, KTx, "#9FB4C2"); Set(r, KSys, "#718798");
                Set(r, KHover, "#FFFFFF"); Set(r, KHoverSoft, "#162736");
                Set(r, KOk, "#34D399"); Set(r, KOkSoft, "#10302A");
                Set(r, KWarn, "#F87171"); Set(r, KWarnSoft, "#341B20");
                // 滚动条：细轨 + 稍亮的圆角滑块，深色下不能是系统那条白槽
                Set(r, KScroll, "#3A5060"); Set(r, KScrollHover, "#557089");
                Set(r, KJsonStr, "#6EE7B7"); Set(r, KJsonNum, "#FCD34D");
                Set(r, KJsonBool, "#C4B5FD"); Set(r, KJsonNull, "#718798");
            }
            else
            {
                Set(r, KPage, "#F1F5F9"); Set(r, KSurface, "#FFFFFF"); Set(r, KSurface2, "#F7F9FC");
                Set(r, KLine, "#E2E8F0"); Set(r, KText, "#1E293B"); Set(r, KMuted, "#64748B");
                Set(r, KAccent, "#4F46E5"); Set(r, KAccentSoft, "#EEF0FF"); Set(r, KAccentLine, "#C7D2FE");
                Set(r, KAccentText, "#FFFFFF"); Set(r, KLog, "#FFFFFF");
                Set(r, KRx, "#4F46E5"); Set(r, KTx, "#475569"); Set(r, KSys, "#94A3B8");
                Set(r, KHover, "#0F172A"); Set(r, KHoverSoft, "#EDF1F7");
                Set(r, KOk, "#16A34A"); Set(r, KOkSoft, "#E8F7EE");
                Set(r, KWarn, "#DC2626"); Set(r, KWarnSoft, "#FDECEC");
                Set(r, KScroll, "#CBD5E1"); Set(r, KScrollHover, "#94A3B8");
                Set(r, KJsonStr, "#0F766E"); Set(r, KJsonNum, "#B45309");
                Set(r, KJsonBool, "#7C3AED"); Set(r, KJsonNull, "#94A3B8");
            }
            var h = Changed;
            if (h != null) h();
        }

        public static void Toggle()
        {
            Apply(!IsDark);
            Cfg.S.Dark = IsDark;
            Cfg.Save();
        }

        static void Set(ResourceDictionary r, string key, string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            r[key] = b;
        }

        public static Brush B(string key) { return (Brush)Application.Current.Resources[key]; }
    }
}
