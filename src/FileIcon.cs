using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CommTool
{
    /// <summary>
    /// 取系统给的文件图标（shell32 的 SHGetFileInfo，即资源管理器里看到的那套）。
    /// 按扩展名缓存：几十万个文件也只会有几十次取图标调用；
    /// exe / lnk / ico 图标各文件不同，按完整路径缓存。
    /// </summary>
    static class FileIcon
    {
        const uint SHGFI_ICON = 0x000000100;
        const uint SHGFI_SMALLICON = 0x000000001;
        const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
        const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;

        static readonly Dictionary<string, ImageSource> _cache =
            new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        static ImageSource _folder;
        static bool _folderTried;

        /// <summary>
        /// 文件夹图标。目录系统不按扩展名归类，走 SHGetFileInfo 只能给具体路径，
        /// 几十万个目录逐个取太浪费，这里取一份缓存住。
        /// </summary>
        public static ImageSource Folder
        {
            get
            {
                if (!_folderTried)
                {
                    _folderTried = true;
                    var probe = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    if (probe.Length > 0) _folder = Load(probe, false);
                }
                return _folder;
            }
        }

        public static ImageSource Get(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;

            string ext = Path.GetExtension(path);
            bool byPath = ext.Length == 0
                          || ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)
                          || ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)
                          || ext.Equals(".ico", StringComparison.OrdinalIgnoreCase);
            string key = byPath ? path : ext;

            ImageSource src;
            if (_cache.TryGetValue(key, out src)) return src;

            src = Load(path, !byPath);
            _cache[key] = src;      // 取不到也缓存 null，避免每次重试
            return src;
        }

        static ImageSource Load(string path, bool byExtension)
        {
            IntPtr h = IntPtr.Zero;
            try
            {
                var info = new SHFILEINFO();
                uint flags = SHGFI_ICON | SHGFI_SMALLICON;
                if (byExtension) flags |= SHGFI_USEFILEATTRIBUTES;

                SHGetFileInfo(path, byExtension ? FILE_ATTRIBUTE_NORMAL : 0,
                    ref info, (uint)Marshal.SizeOf(typeof(SHFILEINFO)), flags);

                h = info.hIcon;
                if (h == IntPtr.Zero) return null;

                var src = Imaging.CreateBitmapSourceFromHIcon(h, Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                src.Freeze();
                return src;
            }
            catch { return null; }
            finally
            {
                if (h != IntPtr.Zero) DestroyIcon(h);
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes,
            ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr hIcon);
    }
}
