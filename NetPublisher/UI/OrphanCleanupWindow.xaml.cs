using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Windows;
using NetPublisher.Models;
using NetPublisher.Services;
using NetPublisher.Themes;

namespace NetPublisher.UI
{
    public partial class OrphanCleanupWindow : Window
    {
        private readonly SolutionProfile _profile;
        private readonly OrphanCleanupService _service;
        private readonly string _mode;
        private readonly Action<string> _log;
        private readonly ObservableCollection<OrphanItem> _items = new ObservableCollection<OrphanItem>();
        private bool _busy;

        public OrphanCleanupWindow(
            SolutionProfile profile,
            ConnectionStore connections,
            string mode,
            Action<string> log)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            InitializeComponent();
            _profile = profile;
            _service = new OrphanCleanupService(connections);
            _mode = string.IsNullOrWhiteSpace(mode) ? OrphanCleanupMode.Completo : mode.Trim();
            _log = log;
            Title = "Orfani — " + _mode;
            lblTitle.Text = "Orfani " + _mode;
            gridOrphans.ItemsSource = _items;
            AppTheme.ApplyButton(btnDelete, ButtonRole.Danger);
            DataGridColumnLayout.Track(gridOrphans, "OrphanCleanup.gridOrphans");
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            await ScanAsync().ConfigureAwait(true);
        }

        private async void btnScan_Click(object sender, RoutedEventArgs e)
        {
            await ScanAsync().ConfigureAwait(true);
        }

        private async System.Threading.Tasks.Task ScanAsync()
        {
            if (_busy) return;
            SetBusy(true, "Ricerca orfani in corso…");
            try
            {
                var result = await _service.ScanAsync(_profile, _mode, Line, CancellationToken.None).ConfigureAwait(true);
                foreach (var existing in _items)
                    existing.PropertyChanged -= Orphan_PropertyChanged;
                _items.Clear();
                if (result != null && result.Items != null)
                {
                    foreach (var item in result.Items)
                    {
                        item.Selezionato = true;
                        item.PropertyChanged += Orphan_PropertyChanged;
                        _items.Add(item);
                    }
                }
                lblCriterio.Text = result != null ? result.Criterio : "";
                lblDestinazione.Text = result != null && !string.IsNullOrWhiteSpace(result.Destinazione)
                    ? "Destinazione: " + result.Destinazione
                    : "";
                RefreshCount();
                lblStatus.Text = _items.Count == 0
                    ? "Nessun orfano. Il server è allineato al pacchetto."
                    : _items.Count + " orfani trovati (tutti preselezionati).";
            }
            catch (Exception ex)
            {
                Line("ERRORE orfani: " + ex.Message);
                lblStatus.Text = ex.Message;
                MessageBox.Show(this, ex.Message, "Orfani — " + _mode, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        private void btnSelectAll_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _items)
                item.Selezionato = true;
            RefreshCount();
        }

        private void btnSelectNone_Click(object sender, RoutedEventArgs e)
        {
            foreach (var item in _items)
                item.Selezionato = false;
            RefreshCount();
        }

        private async void btnDelete_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            var selected = _items.Where(i => i != null && i.Selezionato).ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show(this, "Nessun elemento selezionato.", "Orfani — " + _mode,
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (!ConfirmDelete(selected)) return;
            SetBusy(true, "Eliminazione in corso…");
            try
            {
                await _service.DeleteAsync(_profile, _mode, selected, Line, CancellationToken.None).ConfigureAwait(true);
                lblStatus.Text = "Eliminati " + selected.Count + " elementi. Nuova verifica…";
            }
            catch (Exception ex)
            {
                Line("ERRORE eliminazione orfani: " + ex.Message);
                MessageBox.Show(this, ex.Message, "Orfani — " + _mode, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SetBusy(false, null);
            }
            await ScanAsync().ConfigureAwait(true);
        }

        private void btnClose_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private bool ConfirmDelete(IList<OrphanItem> selected)
        {
            var lines = new List<string>();
            lines.Add("Eliminare " + selected.Count + " elementi dal server?");
            lines.Add("");
            var shown = selected.Take(12).ToList();
            foreach (var item in shown)
            {
                var kind = item.TipoLabel;
                lines.Add("• [" + kind + "] " + (string.IsNullOrWhiteSpace(item.Percorso) ? item.Nome : item.Percorso));
            }
            if (selected.Count > shown.Count)
                lines.Add("• … e altri " + (selected.Count - shown.Count));
            lines.Add("");
            if (selected.Any(i => i.IsDirectory))
                lines.Add("Le cartelle selezionate vengono eliminate con tutto il contenuto.");
            lines.Add("L'operazione non è annullabile.");
            var ask = MessageBox.Show(this, string.Join(Environment.NewLine, lines),
                "Conferma eliminazione — " + _mode,
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            return ask == MessageBoxResult.Yes;
        }

        private void Orphan_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e != null && e.PropertyName == "Selezionato")
                RefreshCount();
        }

        private void RefreshCount()
        {
            var sel = _items.Count(i => i.Selezionato);
            lblCount.Text = _items.Count == 0
                ? "0 orfani"
                : sel + " / " + _items.Count + " selezionati";
        }

        private void SetBusy(bool busy, string status)
        {
            _busy = busy;
            btnScan.IsEnabled = !busy;
            btnSelectAll.IsEnabled = !busy;
            btnSelectNone.IsEnabled = !busy;
            btnDelete.IsEnabled = !busy;
            if (!string.IsNullOrWhiteSpace(status))
                lblStatus.Text = status;
        }

        private void Line(string text)
        {
            _log?.Invoke(text);
        }
    }
}
