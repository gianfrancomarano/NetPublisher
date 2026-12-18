using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NetPublisher.Themes
{
    public enum ButtonRole
    {
        Neutral,
        Primary,
        Danger,
        Success
    }

    /// <summary>
    /// Colori semantici (log, badge stato) e metriche pulsanti.
    /// Chrome UI: stili Theme.* dal tema Plus locale (App.xaml).
    /// </summary>
    public static class AppTheme
    {
        public static readonly Color Success = Color.FromRgb(0x27, 0xAE, 0x60);
        public static readonly Color Warning = Color.FromRgb(0xF3, 0x9C, 0x12);
        public static readonly Color Danger = Color.FromRgb(0xE7, 0x4C, 0x3C);
        public static readonly Color Accent = Color.FromRgb(0x2D, 0x6F, 0xC4);
        public static readonly Color LogSkipBackground = Color.FromRgb(0xFE, 0xF9, 0xC3);
        public static readonly Color LogTransferredBackground = Color.FromRgb(0xDC, 0xFC, 0xE7);
        public static readonly Color LogCleanHostingBackground = Color.FromRgb(0xFF, 0xF4, 0xEC);
        public static readonly Color LogErrorBackground = Color.FromRgb(0xE7, 0x4C, 0x3C);
        public static readonly Color LogLineTextOnLight = Color.FromRgb(0x1A, 0x2B, 0x3C);
        public static readonly Color LogLineTextOnError = Colors.White;
        public static readonly Color ProfileModifiedBackground = Color.FromRgb(0xE7, 0x4C, 0x3C);
        public static readonly Color ProfileSavedBackground = Color.FromRgb(0x27, 0xAE, 0x60);
        public static readonly Color ProfileUnknownBackground = Color.FromRgb(0xF1, 0xC4, 0x0F);
        public static readonly Color ProfileUpdatedBackground = Color.FromRgb(0xD1, 0xF2, 0xDD);
        public const int ActionButtonHeight = 32;

        public static readonly Brush SuccessBrush = Freeze(Success);
        public static readonly Brush WarningBrush = Freeze(Warning);
        public static readonly Brush DangerBrush = Freeze(Danger);
        public static readonly Brush AccentBrush = Freeze(Accent);
        public static readonly Brush LogSkipBackgroundBrush = Freeze(LogSkipBackground);
        public static readonly Brush LogTransferredBackgroundBrush = Freeze(LogTransferredBackground);
        public static readonly Brush LogCleanHostingBackgroundBrush = Freeze(LogCleanHostingBackground);
        public static readonly Brush LogErrorBackgroundBrush = Freeze(LogErrorBackground);
        public static readonly Brush LogLineTextOnLightBrush = Freeze(LogLineTextOnLight);
        public static readonly Brush LogLineTextOnErrorBrush = Freeze(LogLineTextOnError);
        public static readonly Brush ProfileModifiedBackgroundBrush = Freeze(ProfileModifiedBackground);
        public static readonly Brush ProfileSavedBackgroundBrush = Freeze(ProfileSavedBackground);
        public static readonly Brush ProfileUnknownBackgroundBrush = Freeze(ProfileUnknownBackground);
        public static readonly Brush ProfileUpdatedBackgroundBrush = Freeze(ProfileUpdatedBackground);

        private static readonly Dictionary<Color, Brush> _brushCache = new Dictionary<Color, Brush>();

        public static Brush BrushOf(Color color)
        {
            lock (_brushCache)
            {
                Brush brush;
                if (_brushCache.TryGetValue(color, out brush)) return brush;
                brush = Freeze(color);
                _brushCache[color] = brush;
                return brush;
            }
        }

        /// <summary>Brush DynamicResource del tema attivo; fallback se Apply non ancora eseguito.</summary>
        public static Brush ThemeBrush(string key, Brush fallback)
        {
            if (Application.Current != null && Application.Current.TryFindResource(key) is Brush brush)
                return brush;
            return fallback ?? Brushes.Transparent;
        }

        public static Brush ForegroundBrush
        {
            get { return ThemeBrush("Theme.Foreground", LogLineTextOnLightBrush); }
        }

        public static Brush ForegroundMutedBrush
        {
            get { return ThemeBrush("Theme.ForegroundMuted", LogLineTextOnLightBrush); }
        }

        public static Brush BackgroundBrush
        {
            get { return ThemeBrush("Theme.Background", Brushes.White); }
        }

        public static Brush SurfaceBrush
        {
            get { return ThemeBrush("Theme.Surface", Brushes.White); }
        }

        /// <summary>Contenuto di un popup flottante: stile Theme.Popup (bordo + ombra del tema).</summary>
        public static Border WrapPopup(UIElement child, Thickness? padding = null)
        {
            var border = new Border
            {
                Child = child,
                Padding = padding ?? new Thickness(18, 14, 18, 14)
            };
            border.SetResourceReference(FrameworkElement.StyleProperty, "Theme.Popup");
            return border;
        }

        public static void ApplyButton(Button button, bool primary = false)
        {
            ApplyButton(button, primary ? ButtonRole.Primary : ButtonRole.Neutral);
        }

        public static void ApplyButton(Button button, ButtonRole role)
        {
            if (button == null) return;
            if (IsIconButton(button)) return;
            button.Tag = RoleTag(role);
            if (role == ButtonRole.Primary)
            {
                var accent = FindStyle("Theme.AccentButton");
                if (accent != null) button.Style = accent;
            }
            else
                button.ClearValue(Button.StyleProperty);
            ApplyActionButtonMetrics(button);
        }

        public static void ApplyHeaderButton(Button button)
        {
            if (button == null) return;
            button.Tag = "header";
            var shell = FindStyle("Theme.ShellDarkButton");
            if (shell != null) button.Style = shell;
            else button.ClearValue(Button.StyleProperty);
            ApplyActionButtonMetrics(button);
        }

        public static void ApplyActionButtonMetrics(Button button)
        {
            if (button == null) return;
            button.Padding = new Thickness(4, 0, 4, 0);
            button.Height = 28;
            button.MinHeight = 28;
            button.ClearValue(Button.MaxHeightProperty);
        }

        public static bool IsIconButton(Button button)
        {
            var tag = button != null ? button.Tag as string : null;
            if (tag == null) return false;
            return string.Equals(tag, "icon", StringComparison.OrdinalIgnoreCase)
                || string.Equals(tag, "browse", StringComparison.OrdinalIgnoreCase)
                || string.Equals(tag, "header", StringComparison.OrdinalIgnoreCase);
        }

        public static void ApplyIconButton(Button button)
        {
            if (button == null) return;
            button.Tag = "icon";
            button.ClearValue(Button.StyleProperty);
        }

        public static void ApplyBrowseButton(Button button)
        {
            if (button == null) return;
            button.Tag = "browse";
            button.ClearValue(Button.StyleProperty);
            button.Width = 28;
            button.MinWidth = 28;
            button.MaxWidth = 28;
            button.Height = 28;
            button.MinHeight = 28;
            button.MaxHeight = 28;
            button.Padding = new Thickness(0);
            button.Margin = new Thickness(8, 0, 0, 0);
        }

        private static string RoleTag(ButtonRole role)
        {
            switch (role)
            {
                case ButtonRole.Primary: return "primary";
                case ButtonRole.Danger: return "danger";
                case ButtonRole.Success: return "success";
                default: return "neutral";
            }
        }

        private static Style FindStyle(string key)
        {
            var app = Application.Current;
            if (app == null) return null;
            return app.TryFindResource(key) as Style;
        }

        private static Brush Freeze(Color color)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            return brush;
        }
    }
}
