using System;
using System.Threading.Tasks;
using System.Windows;
using NetPublisher.Services;

namespace NetPublisher.UI
{
    /// <summary>Ospita Esplora FTP, la connessione e la barra di avanzamento.</summary>
    public partial class FtpExplorerWindow : Window
    {
        private readonly ProcessProgress _progress;

        /// <summary>Collega Esplora FTP e il log alla barra in fondo alla finestra.</summary>
        public FtpExplorerWindow(ConnectionStore connections, Action<string> log)
        {
            InitializeComponent();
            explorer.Configure(connections, log);
            _progress = new ProcessProgress(operationStatus, _ => { }, (msg, isError) => log?.Invoke(msg));
            explorer.AttachProgress(_progress);
            explorer.ApplyTheme();
        }

        /// <summary>Seleziona la connessione e apre il percorso remoto.</summary>
        public Task OpenAtAsync(string connectionId, string remotePath)
        {
            return explorer.OpenLocationAsync(connectionId, remotePath);
        }

        /// <summary>Ricarica l'elenco connessioni senza cambiare la selezione corrente.</summary>
        public void ReloadConnections()
        {
            explorer.ReloadConnections();
            explorer.RefreshConnectState();
        }

        protected override void OnClosed(EventArgs e)
        {
            explorer.DisconnectSession();
            base.OnClosed(e);
        }
    }
}
