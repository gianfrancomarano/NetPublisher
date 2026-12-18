using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CustomWPFControls.Controls;

namespace NetPublisher.UI
{
    /// <summary>Mostra su una riga la fase corrente, la percentuale effettiva e il tempo trascorso.</summary>
    public partial class OperationStatusBar : UserControl
    {
        private readonly Stopwatch _elapsed = new Stopwatch();
        private readonly DispatcherTimer _elapsedTimer;

        /// <summary>Inizializza la barra e il timer dedicato al tempo trascorso.</summary>
        public OperationStatusBar()
        {
            InitializeComponent();
            _elapsedTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _elapsedTimer.Tick += (_, _) => UpdateElapsed();
        }

        /// <summary>Avvia il cronometro e mostra l’avanzamento iniziale a zero.</summary>
        internal void BeginProgress(string message)
        {
            _elapsed.Restart();
            UpdateElapsed();
            _elapsedTimer.Start();
            ShowProgress(0, message);
        }

        /// <summary>Compatta i valori della fase corrente su una riga e aggiorna la percentuale.</summary>
        internal void ShowProgress(int percent, string message)
        {
            if (!string.IsNullOrWhiteSpace(message))
                PhaseText.Text = string.Join(" · ", CwcOverlayMessageLines.SplitMessageLines(message));
            OperationProgress.Value = percent;
            PercentText.Text = "Corrente " + percent + "%";
            Visibility = Visibility.Visible;
        }

        /// <summary>Ferma il cronometro, nasconde la barra e azzera il testo della fase.</summary>
        internal void HideProgress()
        {
            _elapsedTimer.Stop();
            _elapsed.Stop();
            Visibility = Visibility.Collapsed;
            PhaseText.Text = "";
        }

        /// <summary>Aggiorna il tempo trascorso lasciando invariato l’avanzamento.</summary>
        private void UpdateElapsed()
        {
            var elapsed = _elapsed.Elapsed;
            ElapsedText.Text = $"Tempo trascorso {(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
        }
    }
}
