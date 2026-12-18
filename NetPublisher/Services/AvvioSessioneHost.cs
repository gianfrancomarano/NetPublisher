using System;
using System.Threading.Tasks;
using System.Windows;

namespace NetPublisher.Services
{
    /// <summary>Passi reali di avvio host, con report progresso per lo splash.</summary>
    public static class AvvioSessioneHost
    {
        public static async Task EseguiAsync(IProgress<AvvioStep> progress)
        {
            void Step(int pct, string msg)
            {
                if (progress != null)
                    progress.Report(new AvvioStep(pct, msg));
            }

            Step(5, "Inizializzazione SQLite…");
            await Task.Run(() => SQLitePCL.Batteries_V2.Init()).ConfigureAwait(true);

            Step(15, "Apertura database NetPublisher…");
            await Task.Run(() => NetPublisherDb.EnsureOpened()).ConfigureAwait(true);

            Step(30, "Caricamento preferenze…");
            await Task.Run(() =>
            {
                var prefs = new PreferencesStore();
                PreferencesStore.SetInstance(prefs);
                prefs.Reload();
            }).ConfigureAwait(true);

            Step(42, "Risorse interfaccia…");
            AssicuraCompactDictionary();

            Step(48, "Verifica aggiornamenti (in background)…");
            AvvioServiziBackground.AvviaCheckUpdateInParallelo();

            Step(58, "Lettura stato licenza SoftStore…");
            await Task.Run(() =>
            {
                try { LicenseHost.GetStatus(); }
                catch { /* best effort: UI leggerà di nuovo */ }
            }).ConfigureAwait(true);

            Step(72, "Preparazione store profili e connessioni…");
            await Task.Run(() =>
            {
                try
                {
                    var profiles = new ProfileStore();
                    profiles.ListProfiles();
                    var ftp = new ConnectionStore();
                    ftp.List();
                    var git = new GitConnectionStore();
                    git.List();
                }
                catch { /* MainWindow riproverà */ }
            }).ConfigureAwait(true);

            Step(88, "Servizi pronti.");
        }

        private static void AssicuraCompactDictionary()
        {
            var app = Application.Current;
            if (app == null)
                return;
            var uri = new Uri("pack://application:,,,/Themes/Compact.xaml", UriKind.Absolute);
            foreach (var d in app.Resources.MergedDictionaries)
            {
                if (d != null && d.Source != null
                    && string.Equals(d.Source.ToString(), uri.ToString(), StringComparison.OrdinalIgnoreCase))
                    return;
            }
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = uri });
        }
    }
}
