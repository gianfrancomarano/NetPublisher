using System;
using System.IO;
using System.Windows;
using CustomHelpGenerate;

namespace NetPublisher.Services
{
    internal static class AppHelpHtml
    {
        public static void Open(Window owner)
        {
            try
            {
                var path = Path.Combine(AppContext.BaseDirectory, "Help", "manuale.html");
                if (!File.Exists(path))
                {
                    MessageBox.Show(owner, "Manuale non trovato accanto all'applicazione.", "Aiuto",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                HelpEngine.ApriDaFile(owner, path, new HelpOpzioni { TitoloFinestra = "Manuale NetPublisher" });
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, "Impossibile aprire il manuale.\n" + ex.Message, "Aiuto",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
