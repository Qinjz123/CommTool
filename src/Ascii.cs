using System;
using System.Collections.Generic;

namespace CommTool
{
    /// <summary>
    /// 通讯常用 Ascii 码。与原 CommDemo 的 Ascii 结构完全一致：
    /// 发送前把可见标记（如 &lt;ENQ&gt;）还原成不可见字符，日志显示时再转回标记。
    /// </summary>
    public static class Ascii
    {
        public const string NUL = "\u0000";
        public const string SOH = "\u0001";
        public const string STX = "\u0002";
        public const string ETX = "\u0003";
        public const string EOT = "\u0004";
        public const string ENQ = "\u0005";
        public const string ACK = "\u0006";
        public const string HT = "\u0009";
        public const string LF = "\u000a";
        public const string VT = "\u000b";
        public const string CR = "\u000d";
        public const string SO = "\u000e";
        public const string SI = "\u000f";
        public const string DLE = "\u0010";
        public const string DC1 = "\u0011";
        public const string DC2 = "\u0012";
        public const string DC3 = "\u0013";
        public const string DC4 = "\u0014";
        public const string NAK = "\u0015";
        public const string ETB = "\u0017";
        public const string FS = "\u001c";
        public const string GS = "\u001d";
        public const string RS = "\u001e";
        public const string US = "\u001f";
        public const string SP = "\u0020";

        /// <summary>字段名 → 字符。顺序与原程序反射收集到的声明顺序一致。</summary>
        static readonly KeyValuePair<string, string>[] Map = new KeyValuePair<string, string>[]
        {
            new KeyValuePair<string, string>("NUL", NUL),
            new KeyValuePair<string, string>("SOH", SOH),
            new KeyValuePair<string, string>("STX", STX),
            new KeyValuePair<string, string>("ETX", ETX),
            new KeyValuePair<string, string>("EOT", EOT),
            new KeyValuePair<string, string>("ENQ", ENQ),
            new KeyValuePair<string, string>("ACK", ACK),
            new KeyValuePair<string, string>("HT",  HT),
            new KeyValuePair<string, string>("LF",  LF),
            new KeyValuePair<string, string>("VT",  VT),
            new KeyValuePair<string, string>("CR",  CR),
            new KeyValuePair<string, string>("SO",  SO),
            new KeyValuePair<string, string>("SI",  SI),
            new KeyValuePair<string, string>("DLE", DLE),
            new KeyValuePair<string, string>("DC1", DC1),
            new KeyValuePair<string, string>("DC2", DC2),
            new KeyValuePair<string, string>("DC3", DC3),
            new KeyValuePair<string, string>("DC4", DC4),
            new KeyValuePair<string, string>("NAK", NAK),
            new KeyValuePair<string, string>("ETB", ETB),
            new KeyValuePair<string, string>("FS",  FS),
            new KeyValuePair<string, string>("GS",  GS),
            new KeyValuePair<string, string>("RS",  RS),
            new KeyValuePair<string, string>("US",  US),
            new KeyValuePair<string, string>("SP",  SP),
        };

        /// <summary>把不可见字符转成可见的 Ascii 标记，如 \u0005 → &lt;ENQ&gt;。</summary>
        public static string ToDisplay(string data)
        {
            if (string.IsNullOrEmpty(data)) return data;
            var msg = data;
            foreach (var item in Map) msg = msg.Replace(item.Value, "<" + item.Key + ">");
            return msg;
        }

        /// <summary>把可见标记转回不可见字符，如 &lt;ENQ&gt; → \u0005。</summary>
        public static string ToRaw(string data)
        {
            if (string.IsNullOrEmpty(data)) return data;
            var msg = data;
            foreach (var item in Map) msg = msg.Replace("<" + item.Key + ">", item.Value);
            return msg;
        }
    }
}
