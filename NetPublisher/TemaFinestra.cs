using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace NetPublisher
{
    /// <summary>Applica lo stile del tema alle finestre e alle pagine derivate, e la titlebar scura.</summary>
    internal static class TemaFinestra
    {
        private static bool _attivo;

        public static void Attiva()
        {
            if (_attivo)
                return;
            _attivo = true;
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnWindowLoaded));
            EventManager.RegisterClassHandler(typeof(Page), FrameworkElement.LoadedEvent, new RoutedEventHandler(OnPageLoaded));
        }

        private static void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            var window = sender as Window;
            if (window == null)
                return;
            if (string.Equals(window.GetType().Name, "ThemedWindow", StringComparison.Ordinal))
                return;
            if (window.ReadLocalValue(FrameworkElement.StyleProperty) == DependencyProperty.UnsetValue)
                window.SetResourceReference(FrameworkElement.StyleProperty, "Theme.WindowStyle");
            ApplicaTitleBarScura(window);
        }

        private static void OnPageLoaded(object sender, RoutedEventArgs e)
        {
            var page = sender as Page;
            if (page == null)
                return;
            if (page.ReadLocalValue(FrameworkElement.StyleProperty) == DependencyProperty.UnsetValue)
                page.SetResourceReference(FrameworkElement.StyleProperty, "Theme.PageStyle");
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        private static void ApplicaTitleBarScura(Window window)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
                return;
            int useDark = 1;
            if (DwmSetWindowAttribute(hwnd, 20, ref useDark, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref useDark, sizeof(int));
        }
    }
}