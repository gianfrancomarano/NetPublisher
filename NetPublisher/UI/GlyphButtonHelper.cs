using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NetPublisher.Themes;

namespace NetPublisher.UI
{
    /// <summary>Imposta Content bottone = icona Segoe MDL2 + etichetta (idempotente).</summary>
    public static class GlyphButtonHelper
    {
        private static readonly FontFamily Mdl2Fallback = new FontFamily("Segoe MDL2 Assets");

        public static FontFamily IconFontFamily
        {
            get
            {
                if (Application.Current != null
                    && Application.Current.TryFindResource("Theme.IconFontFamily") is FontFamily fromTheme)
                    return fromTheme;
                return Mdl2Fallback;
            }
        }

        public static void Set(Button button, string glyph, string label)
        {
            if (button == null) return;
            var tag = button.Tag as string;
            if (string.Equals(tag, "icon", StringComparison.OrdinalIgnoreCase)
                || string.Equals(tag, "browse", StringComparison.OrdinalIgnoreCase))
                return;
            var text = label ?? "";
            var icon = new TextBlock
            {
                Text = glyph ?? "",
                FontFamily = IconFontFamily,
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            var caption = new TextBlock
            {
                Text = text,
                VerticalAlignment = VerticalAlignment.Center
            };
            button.Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children = { icon, caption }
            };
        }
    }
}
