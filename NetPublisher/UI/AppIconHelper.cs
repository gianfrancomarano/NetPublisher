using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;

namespace NetPublisher.UI
{
    /// <summary>Imposta l'icona della finestra WPF da pack URI, embedded o file .ico.</summary>
    public static class AppIconHelper
    {
        private const string PackIconUri = "pack://application:,,,/Resources/app.ico";

        public static bool TryApplyPack(Window window)
        {
            if (window == null) return false;
            try
            {
                var uri = new Uri(PackIconUri, UriKind.Absolute);
                var frame = BitmapFrame.Create(uri, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                if (frame.CanFreeze) frame.Freeze();
                window.Icon = frame;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static bool TryApplyEmbedded(Window window, Assembly assembly, string resourceName)
        {
            if (window == null || assembly == null || string.IsNullOrWhiteSpace(resourceName)) return false;
            try
            {
                using (var stream = assembly.GetManifestResourceStream(resourceName))
                {
                    if (stream == null) return false;
                    return ApplyFromStream(window, stream);
                }
            }
            catch
            {
                return false;
            }
        }

        public static bool TryApply(Window window, string[] candidatePaths)
        {
            if (window == null) return false;
            string icoPath = null;
            if (candidatePaths != null)
            {
                foreach (var path in candidatePaths)
                {
                    if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
                    {
                        icoPath = path;
                        break;
                    }
                }
            }
            if (icoPath == null) return false;
            try
            {
                using (var stream = File.OpenRead(icoPath))
                    return ApplyFromStream(window, stream);
            }
            catch
            {
                return false;
            }
        }

        private static bool ApplyFromStream(Window window, Stream stream)
        {
            if (stream == null) return false;
            using (var ms = new MemoryStream())
            {
                stream.CopyTo(ms);
                if (ms.Length == 0) return false;
                ms.Position = 0;
                var decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                if (decoder.Frames == null || decoder.Frames.Count == 0) return false;
                // Preferisci il frame più grande (nitido su titlebar/taskbar HiDPI).
                var frame = decoder.Frames
                    .OrderByDescending(f => f.PixelWidth)
                    .ThenByDescending(f => f.PixelHeight)
                    .First();
                if (frame.CanFreeze) frame.Freeze();
                window.Icon = frame;
                return true;
            }
        }
    }
}
