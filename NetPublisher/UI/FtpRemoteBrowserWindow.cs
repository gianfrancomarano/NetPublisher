using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NetPublisher.Models;
using NetPublisher.Services;
using NetPublisher.Themes;

namespace NetPublisher.UI
{
    /// <summary>Browser cartelle remote FTP (un livello alla volta).</summary>
    public sealed class FtpRemoteBrowserWindow : Window
    {
        private readonly FtpConfig _ftp;
        private readonly TextBlock _lblPath;
        private readonly ListBox _list;
        private readonly Button _btnUp;
        private readonly Button _btnOpen;
        private readonly Button _btnSelect;
        private readonly Button _btnCancel;
        private readonly TextBlock _lblStatus;
        private string _currentPath;
        private bool _busy;

        public string SelectedRemotePath { get; private set; }

        public FtpRemoteBrowserWindow(FtpConfig ftp, string initialPath)
        {
            _ftp = ftp ?? throw new ArgumentNullException(nameof(ftp));
            _currentPath = FtpConnection.NormalizeRemotePath(initialPath);
            Title = "Sfoglia cartelle FTP — " + (_ftp.Host ?? "");
            Width = 560;
            Height = 470;
            MinWidth = 420;
            MinHeight = 340;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ShowInTaskbar = false;
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI");
            FontSize = 12;
            Background = AppTheme.BackgroundBrush;
            Foreground = AppTheme.ForegroundBrush;

            var grid = new Grid { Margin = new Thickness(12) };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _lblPath = new TextBlock
            {
                Text = "Percorso: " + _currentPath,
                Margin = new Thickness(0, 0, 0, 6),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            Grid.SetRow(_lblPath, 0);
            grid.Children.Add(_lblPath);
            _list = new ListBox
            {
                FontSize = 13,
                Background = AppTheme.SurfaceBrush
            };
            _list.MouseDoubleClick += (s, e) => OpenSelected();
            Grid.SetRow(_list, 1);
            grid.Children.Add(_list);
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 8, 0, 0)
            };
            _btnUp = new Button { Content = "Su", Width = 80, Margin = new Thickness(0, 0, 6, 0) };
            _btnOpen = new Button { Content = "Apri", Width = 80, Margin = new Thickness(0, 0, 6, 0) };
            _btnSelect = new Button { Content = "Seleziona", Width = 100, Margin = new Thickness(0, 0, 6, 0), IsDefault = true };
            _btnCancel = new Button { Content = "Annulla", Width = 80, IsCancel = true };
            _btnUp.Click += (s, e) => NavigateUp();
            _btnOpen.Click += (s, e) => OpenSelected();
            _btnSelect.Click += (s, e) => SelectCurrent();
            AppTheme.ApplyButton(_btnUp, ButtonRole.Neutral);
            AppTheme.ApplyButton(_btnOpen, ButtonRole.Neutral);
            AppTheme.ApplyButton(_btnSelect, ButtonRole.Primary);
            AppTheme.ApplyButton(_btnCancel, ButtonRole.Neutral);
            buttons.Children.Add(_btnUp);
            buttons.Children.Add(_btnOpen);
            buttons.Children.Add(_btnSelect);
            buttons.Children.Add(_btnCancel);
            Grid.SetRow(buttons, 2);
            grid.Children.Add(buttons);
            _lblStatus = new TextBlock
            {
                Foreground = AppTheme.ForegroundMutedBrush,
                Margin = new Thickness(0, 8, 0, 0),
                TextWrapping = TextWrapping.Wrap
            };
            Grid.SetRow(_lblStatus, 3);
            grid.Children.Add(_lblStatus);
            Content = grid;
            Loaded += async (s, e) => await LoadListingAsync(_currentPath).ConfigureAwait(true);
        }

        private async Task LoadListingAsync(string path)
        {
            if (_busy) return;
            _busy = true;
            SetBusy(true, "Connessione e lettura cartelle…");
            try
            {
                var dirs = await Task.Run(() => FtpBrowseService.ListDirectories(_ftp, path)).ConfigureAwait(true);
                _currentPath = FtpConnection.NormalizeRemotePath(path);
                _lblPath.Text = "Percorso: " + _currentPath;
                _list.Items.Clear();
                foreach (var d in dirs)
                    _list.Items.Add(d);
                _lblStatus.Text = dirs.Count == 0
                    ? "Nessuna sottocartella (puoi comunque selezionare questo percorso)."
                    : dirs.Count + " cartelle";
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "Errore: " + ex.Message;
                MessageBox.Show(this, ex.Message, Title, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SetBusy(false, null);
                _busy = false;
            }
        }

        private void SetBusy(bool busy, string status)
        {
            _list.IsEnabled = !busy;
            _btnUp.IsEnabled = !busy && _currentPath != "/";
            _btnOpen.IsEnabled = !busy;
            _btnSelect.IsEnabled = !busy;
            if (status != null) _lblStatus.Text = status;
            Cursor = busy ? Cursors.Wait : null;
        }

        private void NavigateUp()
        {
            if (_busy) return;
            var parent = ParentPath(_currentPath);
            var ignored = LoadListingAsync(parent);
        }

        private void OpenSelected()
        {
            if (_busy) return;
            var selected = _list.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(selected)) return;
            var ignored = LoadListingAsync(selected);
        }

        private void SelectCurrent()
        {
            if (_busy) return;
            // Preferisci selezione lista se presente, altrimenti cartella corrente.
            var selected = _list.SelectedItem as string;
            SelectedRemotePath = string.IsNullOrWhiteSpace(selected)
                ? _currentPath
                : FtpConnection.NormalizeRemotePath(selected);
            DialogResult = true;
            Close();
        }

        private static string ParentPath(string path)
        {
            var p = FtpConnection.NormalizeRemotePath(path);
            if (p == "/") return "/";
            var idx = p.LastIndexOf('/');
            if (idx <= 0) return "/";
            return FtpConnection.NormalizeRemotePath(p.Substring(0, idx));
        }

    }
}
