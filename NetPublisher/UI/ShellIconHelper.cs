using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NetPublisher.UI
{
    internal static class ShellIconHelper
    {
        private const uint SHGFI_ICON = 0x000000100;
        private const uint SHGFI_SMALLICON = 0x000000001;
        private const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
        private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;
        private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;

        private static readonly object Sync = new object();
        private static readonly Dictionary<string, ImageSource> Cache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        private static ImageSource _folderIcon;

        public static ImageSource ForItem(bool isDirectory, string name)
        {
            if (isDirectory)
                return FolderIcon();
            var ext = GetExtension(name);
            lock (Sync)
            {
                ImageSource icon;
                if (Cache.TryGetValue(ext, out icon) && icon != null)
                    return icon;
                icon = FromShell(string.IsNullOrEmpty(ext) ? "file" : "file" + ext, FILE_ATTRIBUTE_NORMAL);
                if (icon != null)
                    Cache[ext] = icon;
                return icon;
            }
        }

        public static ImageSource FolderIcon()
        {
            lock (Sync)
            {
                if (_folderIcon != null)
                    return _folderIcon;
                _folderIcon = FromShell("folder", FILE_ATTRIBUTE_DIRECTORY);
                return _folderIcon;
            }
        }

        private static string GetExtension(string name)
        {
            if (string.IsNullOrWhiteSpace(name))
                return "";
            var idx = name.LastIndexOf('.');
            if (idx <= 0 || idx == name.Length - 1)
                return "";
            return name.Substring(idx);
        }

        private static ImageSource FromShell(string fakeName, uint attributes)
        {
            var info = new SHFILEINFO();
            var handle = SHGetFileInfo(
                fakeName,
                attributes,
                ref info,
                (uint)Marshal.SizeOf(typeof(SHFILEINFO)),
                SHGFI_ICON | SHGFI_SMALLICON | SHGFI_USEFILEATTRIBUTES);
            if (handle == IntPtr.Zero || info.hIcon == IntPtr.Zero)
                return null;
            try
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(
                    info.hIcon,
                    Int32Rect.Empty,
                    BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally
            {
                DestroyIcon(info.hIcon);
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SHGetFileInfo(
            string pszPath,
            uint dwFileAttributes,
            ref SHFILEINFO psfi,
            uint cbFileInfo,
            uint uFlags);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr hIcon);
    }
}
