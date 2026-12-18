using System;
using System.Threading.Tasks;
using System.Windows;
using NetPublisher.Services;

namespace NetPublisher.UI
{
    public partial class SplashAvvioWindow : Window
    {
        public Exception Errore { get; private set; }

        public SplashAvvioWindow()
        {
            InitializeComponent();
        }

        /// <summary>Esegue i servizi di avvio senza chiudere la finestra (la chiude App dopo Show della Main).</summary>
        public async Task EseguiAvvioAsync()
        {
            AggiornaProgresso(2, "Avvio servizi…");
            try
            {
                var progress = new Progress<AvvioStep>(p => AggiornaProgresso(p.Percentuale, p.Messaggio));
                await AvvioSessioneHost.EseguiAsync(progress).ConfigureAwait(true);
                AggiornaProgresso(92, "Apertura finestra principale…");
                await Task.Delay(80).ConfigureAwait(true);
                AggiornaProgresso(100, "Pronto.");
            }
            catch (Exception ex)
            {
                Errore = ex;
                AggiornaProgresso(100, "Avvio non riuscito: " + ex.Message);
                await Task.Delay(600).ConfigureAwait(true);
            }
        }

        private void AggiornaProgresso(int pct, string msg)
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(() => AggiornaProgresso(pct, msg)));
                return;
            }
            var v = Math.Max(0, Math.Min(100, pct));
            BarSplash.Value = v;
            TxtSplashPct.Text = v + "%";
            if (!string.IsNullOrWhiteSpace(msg))
                TxtSplashMsg.Text = msg;
        }
    }
}
