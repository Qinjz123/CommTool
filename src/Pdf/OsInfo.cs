using System;
using System.Runtime.InteropServices;

namespace CommTool
{
    /// <summary>真实系统版本检测（RtlGetVersion 不受兼容性清单影响）。</summary>
    static class OsInfo
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct RTL_OSVERSIONINFOW
        {
            public uint dwOSVersionInfoSize;
            public uint dwMajorVersion;
            public uint dwMinorVersion;
            public uint dwBuildNumber;
            public uint dwPlatformId;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 128)]
            public char[] szCSDVersion;
        }

        [DllImport("ntdll.dll")]
        static extern int RtlGetVersion(ref RTL_OSVERSIONINFOW v);

        static bool _done;
        static uint _major, _minor, _build;

        static void Probe()
        {
            if (_done) return;
            _done = true;
            try
            {
                var v = new RTL_OSVERSIONINFOW();
                v.szCSDVersion = new char[128];
                v.dwOSVersionInfoSize = (uint)Marshal.SizeOf(typeof(RTL_OSVERSIONINFOW));
                if (RtlGetVersion(ref v) == 0)
                {
                    _major = v.dwMajorVersion;
                    _minor = v.dwMinorVersion;
                    _build = v.dwBuildNumber;
                    return;
                }
            }
            catch { }
            try
            {
                var ov = Environment.OSVersion.Version;
                _major = (uint)ov.Major;
                _minor = (uint)ov.Minor;
                _build = (uint)ov.Build;
            }
            catch { }
        }

        public static uint Major { get { Probe(); return _major; } }
        public static uint Minor { get { Probe(); return _minor; } }
        public static uint Build { get { Probe(); return _build; } }

        /// <summary>Windows.Data.Pdf 需要 Windows 10（1607 起为 14393，RTM 10240 就有，这里按 10240 起放行）。</summary>
        public static bool CanRenderPdf
        {
            get { Probe(); return _major >= 10 && _build >= 10240; }
        }

        /// <summary>简明的系统名，界面上提示用。</summary>
        public static string Name
        {
            get
            {
                Probe();
                if (_major == 0) return "未知系统";
                if (_major == 6 && _minor == 1) return "Windows 7";
                if (_major == 6 && _minor == 2) return "Windows 8";
                if (_major == 6 && _minor == 3) return "Windows 8.1";
                if (_major >= 10) return "Windows 10/11";
                return "Windows " + _major + "." + _minor;
            }
        }
    }
}
