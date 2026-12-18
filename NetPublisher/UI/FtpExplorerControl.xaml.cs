using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using NetPublisher.Models;
using NetPublisher.Services;
using NetPublisher.Themes;

namespace NetPublisher.UI
{
    public partial class FtpExplorerControl : UserControl
    {
        private readonly FtpFileManagerService _service = new FtpFileManagerService();
        private ConnectionStore _connections;
        private Action<string> _log;
        private ProcessProgress _progress;
        private bool _loadingConnection;
        private string _currentPath = "/";
        private FtpExplorerItem _clipboardItem;
        private bool _clipboardMove;
        private bool _busy;
        private bool _connected;

        public FtpExplorerControl()
        {
            InitializeComponent();
            DataGridColumnLayout.Track(gridItems, "FtpExplorer.gridItems");
            Loaded += (s, e) => RefreshConnectState();
        }

        public void Configure(ConnectionStore connections, Action<string> log)
        {
            _connections = connections;
            _log = log;
            if (cmbExplorerConnection != null)
            {
                cmbExplorerConnection.SelectionChanged -= ExplorerConnection_SelectionChanged;
                cmbExplorerConnection.SelectionChanged += ExplorerConnection_SelectionChanged;
            }
            ReloadConnectionList(null);
            RefreshConnectState();
        }

        public void ReloadConnections(string selectId = null)
        {
            ReloadConnectionList(selectId ?? GetSelectedConnectionId());
        }

        public void AttachProgress(ProcessProgress progress)
        {
            _progress = progress;
        }

        public void ApplyTheme()
        {
            AppTheme.ApplyButton(btnDelete, ButtonRole.Danger);
            GlyphButtonHelper.Set(btnConnect, "\uE968", "Connetti");
            GlyphButtonHelper.Set(btnUp, "\uE74A", "Indietro");
            GlyphButtonHelper.Set(btnRefresh, "\uE72C", "Aggiorna");
            GlyphButtonHelper.Set(btnUpload, "\uE898", "Upload");
            GlyphButtonHelper.Set(btnDownload, "\uE896", "Download");
            GlyphButtonHelper.Set(btnNewFolder, "\uE8B7", "Nuova cartella");
            GlyphButtonHelper.Set(btnRename, "\uE8AC", "Rinomina");
            GlyphButtonHelper.Set(btnDelete, "\uE74D", "Elimina");
            GlyphButtonHelper.Set(btnCopy, "\uE8C8", "Copia");
            GlyphButtonHelper.Set(btnCut, "\uE8C6", "Taglia");
            GlyphButtonHelper.Set(btnPaste, "\uE77F", "Incolla");
            GlyphButtonHelper.Set(btnPerms, "\uE72E", "Permessi");
            UpdatePathBreadcrumb();
        } 

        private void ExplorerConnection_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loadingConnection) return;
            DisconnectSession();
            RefreshConnectState();
        }

        public void DisconnectSession()
        {
            _connected = false;
            gridItems.ItemsSource = null;
            _currentPath = "/";
            RebuildPathBreadcrumb();
            lblStatus.Text = BuildDisconnectedStatus();
            SetButtonsEnabled(!_busy);
        }

        public void RefreshConnectState()
        {
            if (!_connected)
                lblStatus.Text = BuildDisconnectedStatus();
            SetButtonsEnabled(!_busy);
        }

        public async Task ConnectAsync()
        {
            await ConnectInternalAsync().ConfigureAwait(true);
        }

        private bool CanUseExplorer()
        {
            return HasUsableConfig(BuildExplorerFtpConfig());
        }

        public async Task RefreshListingAsync(bool reportProgress = true)
        {
            if (_busy) return;
            if (!_connected && CanUseExplorer())
            {
                await ConnectInternalAsync().ConfigureAwait(true);
                return;
            }
            if (!_connected) return;
            if (reportProgress && !CanStartProgress()) return;
            var ftp = GetActiveConfigOrThrow();
            _busy = true;
            SetButtonsEnabled(false);
            lblStatus.Text = "Caricamento...";
            if (reportProgress)
            {
                _progress?.Begin("Esplora FTP: elenco");
                _progress?.ReportPhase(20, "Lettura cartella…");
            }
            try
            {
                var path = FtpConnection.NormalizeRemotePath(_currentPath);
                var rows = await Task.Run(() => _service.List(path, ftp)).ConfigureAwait(true);
                _currentPath = path;
                BindGridItems(rows);
                var msg = "Connesso · " + rows.Count + " elementi";
                lblStatus.Text = msg;
                if (reportProgress)
                    _progress?.EndSuccess(msg);
            }
            catch (Exception ex)
            {
                _connected = false;
                lblStatus.Text = "Errore: " + ex.Message;
                _log?.Invoke("Explorer FTP: errore listing - " + ex.Message);
                if (reportProgress)
                    _progress?.EndFailure(ex.Message);
            }
            finally
            {
                SetButtonsEnabled(true);
                _busy = false;
            }
        }

        public async Task OpenLocationAsync(string connectionId, string remotePath)
        {
            if (_busy) return;
            var path = FtpConnection.NormalizeRemotePath(string.IsNullOrWhiteSpace(remotePath) ? "/" : remotePath);
            _loadingConnection = true;
            try
            {
                SelectConnectionInCombo(connectionId);
            }
            finally
            {
                _loadingConnection = false;
            }
            _currentPath = path;
            RebuildPathBreadcrumb();
            await ConnectInternalAsync().ConfigureAwait(true);
        }

        private void SelectConnectionInCombo(string connectionId)
        {
            if (cmbExplorerConnection == null) return;
            var idx = 0;
            if (!string.IsNullOrWhiteSpace(connectionId))
            {
                for (var i = 0; i < cmbExplorerConnection.Items.Count; i++)
                {
                    var item = cmbExplorerConnection.Items[i] as ConnectionItem;
                    if (item != null && string.Equals(item.Id, connectionId, StringComparison.OrdinalIgnoreCase))
                    {
                        idx = i;
                        break;
                    }
                }
            }
            cmbExplorerConnection.SelectedIndex = idx;
        }

        private FtpConfig GetActiveConfigOrThrow()
        {
            var ftp = BuildExplorerFtpConfig();
            if (!HasUsableConfig(ftp))
                throw new InvalidOperationException("Seleziona una connessione FTP salvata (Host e Username).");
            return ftp;
        }

        private FtpConfig BuildExplorerFtpConfig()
        {
            var path = string.IsNullOrWhiteSpace(_currentPath) ? "/" : _currentPath;
            var draft = new FtpConfig
            {
                ConnectionId = GetSelectedConnectionId() ?? "",
                RemotePath = FtpConnection.NormalizeRemotePath(path)
            };
            if (_connections == null) return draft;
            try
            {
                return _connections.ResolveForUpload(draft);
            }
            catch
            {
                return draft;
            }
        }

        private static bool HasUsableConfig(FtpConfig ftp)
        {
            return ftp != null
                && !string.IsNullOrWhiteSpace(ftp.Host)
                && !string.IsNullOrWhiteSpace(ftp.Username);
        }

        private void ReloadConnectionList(string selectId)
        {
            if (cmbExplorerConnection == null) return;
            _loadingConnection = true;
            try
            {
                cmbExplorerConnection.Items.Clear();
                cmbExplorerConnection.Items.Add(new ConnectionItem(null, "(nessuna)"));
                if (_connections != null)
                {
                    foreach (var c in _connections.List())
                    {
                        var label = !string.IsNullOrWhiteSpace(c.Name) ? c.Name.Trim() : (c.Host ?? "").Trim();
                        if (string.IsNullOrWhiteSpace(label)) label = c.Id;
                        cmbExplorerConnection.Items.Add(new ConnectionItem(c.Id, label));
                    }
                }
                var idx = 0;
                if (!string.IsNullOrWhiteSpace(selectId))
                {
                    for (var i = 0; i < cmbExplorerConnection.Items.Count; i++)
                    {
                        var item = cmbExplorerConnection.Items[i] as ConnectionItem;
                        if (item != null && string.Equals(item.Id, selectId, StringComparison.OrdinalIgnoreCase))
                        {
                            idx = i;
                            break;
                        }
                    }
                }
                cmbExplorerConnection.SelectedIndex = idx;
            }
            finally
            {
                _loadingConnection = false;
            }
        }

        private string GetSelectedConnectionId()
        {
            var item = cmbExplorerConnection != null ? cmbExplorerConnection.SelectedItem as ConnectionItem : null;
            return item != null ? item.Id : null;
        }

        private sealed class ConnectionItem
        {
            public string Id { get; }
            public string Label { get; }
            public ConnectionItem(string id, string label)
            {
                Id = id;
                Label = label ?? "";
            }
            public override string ToString() => Label;
        }

        private void SetButtonsEnabled(bool enabled)
        {
            var canUse = enabled && CanUseExplorer();
            btnConnect.IsEnabled = canUse;
            var ops = canUse;
            btnUp.IsEnabled = ops && CanGoUp();
            btnRefresh.IsEnabled = ops;
            btnUpload.IsEnabled = ops;
            btnDownload.IsEnabled = ops;
            btnNewFolder.IsEnabled = ops;
            btnRename.IsEnabled = ops;
            btnDelete.IsEnabled = ops;
            btnCopy.IsEnabled = ops;
            btnCut.IsEnabled = ops;
            btnPaste.IsEnabled = ops && _clipboardItem != null;
            btnPerms.IsEnabled = ops;
            UpdatePathBreadcrumb();
        }

        private void BindGridItems(IList<FtpExplorerItem> rows)
        {
            gridItems.ItemsSource = rows;
        }

        private void UpdatePathBreadcrumb()
        {
            RebuildPathBreadcrumb();
        }

        private void RebuildPathBreadcrumb()
        {
            if (pnlPathBreadcrumb == null) return;
            pnlPathBreadcrumb.Children.Clear();
            if (!_connected)
            {
                pnlPathBreadcrumb.Children.Add(new TextBlock
                {
                    Text = "/",
                    VerticalAlignment = VerticalAlignment.Center,
                    Foreground = AppTheme.ForegroundMutedBrush
                });
                return;
            }
            var path = FtpConnection.NormalizeRemotePath(_currentPath);
            var atRoot = path == "/";

            AddBreadcrumbSegment("/", "/", atRoot);

            if (atRoot) return;
            
            var parts = path.TrimStart('/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            var acc = "";
            
            for (var i = 0; i < parts.Length; i++)
            {
                if (i > 0) AddBreadcrumbSlash();
                acc = acc + "/" + parts[i];
                var full = FtpConnection.NormalizeRemotePath(acc);
                var isLast = i == parts.Length - 1;
                AddBreadcrumbSegment(parts[i], full, isLast);
            }
        }

        private void AddBreadcrumbSlash()
        {
            pnlPathBreadcrumb.Children.Add(new TextBlock
            {
                Text = "/",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 1, 0),
                Foreground = AppTheme.ForegroundMutedBrush
            });
        }

        private void AddBreadcrumbSegment(string label, string fullPath, bool isCurrent)
        {
            var canClick = _connected;
            var link = new TextBlock
            {
                Text = label,
                Tag = fullPath,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 1, 0),
                Cursor = canClick ? System.Windows.Input.Cursors.Hand : System.Windows.Input.Cursors.Arrow,
                Foreground = isCurrent
                    ? AppTheme.ForegroundBrush
                    : AppTheme.ThemeBrush("Theme.Accent", AppTheme.AccentBrush),
                FontWeight = isCurrent ? FontWeights.SemiBold : FontWeights.Normal,
                TextDecorations = canClick && !isCurrent ? TextDecorations.Underline : null,
                ToolTip = canClick ? ("Vai a " + fullPath) : fullPath,
                IsHitTestVisible = canClick
            };
            if (canClick)
            {
                link.MouseLeftButtonUp += PathBreadcrumb_MouseLeftButtonUp;
                link.MouseEnter += (s, e) => link.Cursor = System.Windows.Input.Cursors.Hand;
            }
            pnlPathBreadcrumb.Children.Add(link);
        }

        private async void PathBreadcrumb_MouseLeftButtonUp(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            //if (_busy || !_connected) return;
            if (!_connected) return;

            var link = sender as TextBlock;
            var path = link != null ? link.Tag as string : null;
            if (string.IsNullOrWhiteSpace(path)) return;
            var normalized = FtpConnection.NormalizeRemotePath(path);
            if (string.Equals(FtpConnection.NormalizeRemotePath(_currentPath), normalized, StringComparison.OrdinalIgnoreCase))
            {
                await RefreshListingAsync().ConfigureAwait(true);
                return;
            }
            await NavigateToPathAsync(normalized).ConfigureAwait(true);
        }

        private async Task NavigateToPathAsync(string path)
        {
            if (_busy) return;
            _currentPath = FtpConnection.NormalizeRemotePath(path);
            await RefreshListingAsync().ConfigureAwait(true);
        }

        private async Task ExecuteAsync(string name, Action action)
        {
            if (_busy) return;
            if (!CanStartProgress()) return;
            if (!_connected && CanUseExplorer())
            {
                await ConnectInternalAsync().ConfigureAwait(true);
                if (!_connected) return;
            }
            if (!_connected) return;
            _busy = true;
            SetButtonsEnabled(false);
            lblStatus.Text = name + "...";
            _progress?.Begin("Esplora FTP: " + name);
            _progress?.ReportPhase(5, name + "…");
            try
            {
                await Task.Run(action).ConfigureAwait(true);
                _log?.Invoke("Explorer FTP: " + name + " OK");
                _progress?.EndSuccess(name + " completato");
                lblStatus.Text = name + " completato";
                _busy = false;
                await RefreshListingAsync(false).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                lblStatus.Text = "Errore: " + ex.Message;
                _log?.Invoke("Explorer FTP: " + name + " errore - " + ex.Message);
                _progress?.EndFailure(ex.Message);
                MessageBox.Show(Window.GetWindow(this), ex.Message, "Esplora FTP", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _busy = false;
                SetButtonsEnabled(true);
            }
        }

        private bool CanStartProgress()
        {
            if (_progress != null && _progress.IsBusy)
            {
                lblStatus.Text = "Attendi la fine dell'operazione in corso.";
                return false;
            }
            return true;
        }

        private void SetIdleStatus(string message)
        {
            lblStatus.Text = message;
            if (_progress != null && !_progress.IsBusy)
                _progress.ResetIdle(message);
        }

        private List<FtpExplorerItem> SelectedItems()
        {
            var list = new List<FtpExplorerItem>();
            foreach (var item in gridItems.SelectedItems)
            {
                if (item is FtpExplorerItem row && !row.IsParentEntry) list.Add(row);
            }
            return list;
        }

        private async void btnConnect_Click(object sender, RoutedEventArgs e)
        {
            await ConnectInternalAsync().ConfigureAwait(true);
        }

        private async Task ConnectInternalAsync()
        {
            if (_busy) return;
            if (!CanStartProgress()) return;
            var ftp = GetActiveConfigOrThrow();
            _busy = true;
            SetButtonsEnabled(false);
            lblStatus.Text = "Connessione a " + ftp.Host + "...";
            _progress?.Begin("Esplora FTP: connessione");
            _progress?.ReportPhase(15, "Connessione a " + ftp.Host + "…");
            try
            {
                var root = FtpConnection.NormalizeRemotePath(_currentPath);
                _currentPath = root;
                _progress?.ReportPhase(40, "Lettura " + root + "…");
                var rows = await Task.Run(() => _service.List(root, ftp)).ConfigureAwait(true);
                _connected = true;
                BindGridItems(rows);
                var ssl = ftp.UseSsl ? " FTPS" : "";
                var msg = "Connesso a " + ftp.Host + ":" + (ftp.Port <= 0 ? 21 : ftp.Port) + ssl + " · " + rows.Count + " elementi";
                lblStatus.Text = msg;
                _log?.Invoke("Explorer FTP: connesso → " + root);
                _progress?.EndSuccess(msg);
            }
            catch (Exception ex)
            {
                _connected = false;
                gridItems.ItemsSource = null;
                lblStatus.Text = "Connessione fallita: " + ex.Message;
                _log?.Invoke("Explorer FTP: connessione fallita - " + ex.Message);
                _progress?.EndFailure(ex.Message);
                MessageBox.Show(Window.GetWindow(this), ex.Message, "Esplora FTP", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _busy = false;
                SetButtonsEnabled(true);
            }
        }

        private async void btnRefresh_Click(object sender, RoutedEventArgs e)
        {
            await RefreshListingAsync().ConfigureAwait(true);
        }

        private async void btnUp_Click(object sender, RoutedEventArgs e)
        {
            if (!CanGoUp()) return;
            await NavigateToPathAsync(ParentPath(_currentPath)).ConfigureAwait(true);
        }

        private bool CanGoUp()
        {
            if (!_connected) return false;
            return FtpConnection.NormalizeRemotePath(_currentPath) != "/";
        }

        private static string ParentPath(string path)
        {
            var p = FtpConnection.NormalizeRemotePath(path);
            if (p == "/") return "/";
            var idx = p.LastIndexOf('/');
            if (idx <= 0) return "/";
            return FtpConnection.NormalizeRemotePath(p.Substring(0, idx));
        }

        private async void gridItems_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (!(gridItems.SelectedItem is FtpExplorerItem item) || !item.IsDirectory || item.IsParentEntry) return;
            await NavigateToPathAsync(item.FullPath).ConfigureAwait(true);
        }

        private async void btnUpload_Click(object sender, RoutedEventArgs e)
        {
            var ftp = GetActiveConfigOrThrow();
            var kind = PromptUploadKind();
            if (kind == null) return;
            var paths = new List<string>();
            if (kind == true)
            {
                var dlg = new Microsoft.Win32.OpenFileDialog { Multiselect = true, Title = "Seleziona file da caricare" };
                if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
                paths.AddRange(dlg.FileNames);
            }
            else
            {
                using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
                {
                    dlg.Description = "Seleziona cartella da caricare";
                    dlg.ShowNewFolderButton = false;
                    if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                    paths.Add(dlg.SelectedPath);
                }
            }
            if (paths.Count == 0) return;
            await ExecuteAsync("Upload", () => _service.UploadLocalItems(ftp, paths, _currentPath, _progress)).ConfigureAwait(true);
        }

        private async void btnDownload_Click(object sender, RoutedEventArgs e)
        {
            var selected = SelectedItems();
            if (selected.Count == 0)
            {
                SetIdleStatus("Seleziona file o cartelle da scaricare.");
                return;
            }
            var ftp = GetActiveConfigOrThrow();
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "Seleziona cartella locale per il download";
                dlg.ShowNewFolderButton = true;
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                await ExecuteAsync("Download", () => _service.DownloadRemoteItems(ftp, selected, dlg.SelectedPath, _progress)).ConfigureAwait(true);
            }
        }

        private async void btnNewFolder_Click(object sender, RoutedEventArgs e)
        {
            var name = Prompt("Nome nuova cartella:", "Esplora FTP", "NuovaCartella");
            if (string.IsNullOrWhiteSpace(name)) return;
            var ftp = GetActiveConfigOrThrow();
            var path = _currentPath == "/" ? "/" + name.Trim('/') : _currentPath.TrimEnd('/') + "/" + name.Trim('/');
            await ExecuteAsync("Crea cartella", () => _service.CreateDirectory(ftp, path)).ConfigureAwait(true);
        }

        private async void btnRename_Click(object sender, RoutedEventArgs e)
        {
            if (!(gridItems.SelectedItem is FtpExplorerItem item) || item.IsParentEntry) return;
            var newName = Prompt("Nuovo nome:", "Rinomina", item.Name);
            if (string.IsNullOrWhiteSpace(newName) || string.Equals(newName, item.Name, StringComparison.OrdinalIgnoreCase)) return;
            var ftp = GetActiveConfigOrThrow();
            var target = _currentPath == "/" ? "/" + newName.Trim('/') : _currentPath.TrimEnd('/') + "/" + newName.Trim('/');
            await ExecuteAsync("Rinomina", () => _service.Rename(ftp, item.FullPath, target)).ConfigureAwait(true);
        }

        private async void btnDelete_Click(object sender, RoutedEventArgs e)
        {
            var selected = SelectedItems();
            if (selected.Count == 0)
            {
                SetIdleStatus("Seleziona file o cartelle da eliminare.");
                return;
            }
            var names = string.Join(", ", selected.ConvertAll(x => x.Name));
            var ask = MessageBox.Show(Window.GetWindow(this), "Eliminare: " + names + " ?", "Conferma delete", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (ask != MessageBoxResult.Yes) return;
            var ftp = GetActiveConfigOrThrow();
            await ExecuteAsync("Delete", () => _service.Delete(ftp, selected, _progress)).ConfigureAwait(true);
        }

        private void btnCopy_Click(object sender, RoutedEventArgs e)
        {
            var item = gridItems.SelectedItem as FtpExplorerItem;
            if (item != null && item.IsParentEntry) item = null;
            _clipboardItem = item;
            _clipboardMove = false;
            SetButtonsEnabled(!_busy);
            SetIdleStatus(_clipboardItem == null ? "Nessun elemento selezionato." : "Copiato: " + _clipboardItem.Name);
        }

        private void btnCut_Click(object sender, RoutedEventArgs e)
        {
            var item = gridItems.SelectedItem as FtpExplorerItem;
            if (item != null && item.IsParentEntry) item = null;
            _clipboardItem = item;
            _clipboardMove = true;
            SetButtonsEnabled(!_busy);
            SetIdleStatus(_clipboardItem == null ? "Nessun elemento selezionato." : "Tagliato: " + _clipboardItem.Name);
        }

        private async void btnPaste_Click(object sender, RoutedEventArgs e)
        {
            if (_clipboardItem == null) return;
            var ftp = GetActiveConfigOrThrow();
            var name = _clipboardItem.Name;
            var targetPath = _currentPath == "/" ? "/" + name : _currentPath.TrimEnd('/') + "/" + name;
            if (_clipboardMove)
            {
                await ExecuteAsync("Sposta", () => _service.Move(ftp, _clipboardItem.FullPath, targetPath)).ConfigureAwait(true);
                _clipboardItem = null;
                _clipboardMove = false;
            }
            else
                await ExecuteAsync("Copia", () => _service.Copy(ftp, _clipboardItem, _currentPath, _progress)).ConfigureAwait(true);
        }

        private async void btnPerms_Click(object sender, RoutedEventArgs e)
        {
            if (!(gridItems.SelectedItem is FtpExplorerItem item) || item.IsParentEntry) return;
            var fallback = item.IsDirectory ? "755" : "644";
            var input = PromptPermissions(item.Name, item.Permissions, fallback);
            if (string.IsNullOrWhiteSpace(input)) return;
            var ftp = GetActiveConfigOrThrow();
            string chmodWarn = null;
            await ExecuteAsync("Permessi", () =>
            {
                chmodWarn = _service.TryChangePermissions(ftp, item.FullPath, input);
            }).ConfigureAwait(true);
            if (!string.IsNullOrWhiteSpace(chmodWarn))
                MessageBox.Show(Window.GetWindow(this), chmodWarn, "Permessi FTP", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private bool? PromptUploadKind()
        {
            var owner = Window.GetWindow(this);
            var window = CreateFitDialog("Upload", owner);
            var root = new StackPanel();
            root.Children.Add(new TextBlock { Text = "Cosa vuoi caricare sul server?", Margin = new Thickness(0, 0, 0, 12) });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var files = new Button { Content = "File", MinWidth = 80, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 6, 0), IsDefault = true };
            var folder = new Button { Content = "Cartella", MinWidth = 80, Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 6, 0) };
            var cancel = new Button { Content = "Annulla", MinWidth = 80, Padding = new Thickness(12, 4, 12, 4), IsCancel = true };
            bool? choice = null;
            files.Click += (s, ev) => { choice = true; window.DialogResult = true; };
            folder.Click += (s, ev) => { choice = false; window.DialogResult = true; };
            AppTheme.ApplyButton(files, ButtonRole.Primary);
            AppTheme.ApplyButton(folder, ButtonRole.Neutral);
            AppTheme.ApplyButton(cancel, ButtonRole.Neutral);
            GlyphButtonHelper.Set(files, "\uE8A5", "File");
            GlyphButtonHelper.Set(folder, "\uE8B7", "Cartella");
            GlyphButtonHelper.Set(cancel, "\uE711", "Annulla");
            buttons.Children.Add(files);
            buttons.Children.Add(folder);
            buttons.Children.Add(cancel);
            root.Children.Add(buttons);
            window.Content = AppTheme.WrapPopup(root);
            var result = window.ShowDialog();
            return result == true ? choice : null;
        }

        private string Prompt(string caption, string title, string defaultValue)
        {
            var owner = Window.GetWindow(this);
            var window = CreateFitDialog(title, owner);
            var root = new StackPanel { MinWidth = 280 };
            root.Children.Add(new TextBlock { Text = caption, Margin = new Thickness(0, 0, 0, 6) });
            var txt = new TextBox { Text = defaultValue ?? "", MinHeight = 28, MinWidth = 260 };
            root.Children.Add(txt);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            var ok = new Button { Content = "OK", MinWidth = 72, Padding = new Thickness(12, 4, 12, 4), IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
            var cancel = new Button { Content = "Annulla", MinWidth = 72, Padding = new Thickness(12, 4, 12, 4), IsCancel = true };
            ok.Click += (s, ev) => window.DialogResult = true;
            AppTheme.ApplyButton(ok, ButtonRole.Primary);
            AppTheme.ApplyButton(cancel, ButtonRole.Neutral);
            GlyphButtonHelper.Set(ok, "\uE73E", "OK");
            GlyphButtonHelper.Set(cancel, "\uE711", "Annulla");
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            root.Children.Add(buttons);
            window.Content = AppTheme.WrapPopup(root);
            txt.SelectAll();
            txt.Focus();
            var result = window.ShowDialog();
            return result == true ? txt.Text : null;
        }

        private string PromptPermissions(string itemName, string current, string fallback)
        {
            var bits = ParsePermissionBits(current, fallback);
            var owner = Window.GetWindow(this);
            var window = CreateFitDialog("Permessi", owner);
            var root = new StackPanel();
            var caption = string.IsNullOrWhiteSpace(itemName) ? "Imposta permessi Unix" : "Permessi di «" + itemName + "»";
            root.Children.Add(new TextBlock { Text = caption, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap, MaxWidth = 360 });
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            AddPermHeader(grid, 1, "Lettura");
            AddPermHeader(grid, 2, "Scrittura");
            AddPermHeader(grid, 3, "Esecuzione");
            var boxes = new CheckBox[9];
            AddPermRow(grid, 1, "Proprietario", bits, 0, boxes);
            AddPermRow(grid, 2, "Gruppo", bits, 3, boxes);
            AddPermRow(grid, 3, "Altri", bits, 6, boxes);
            root.Children.Add(grid);
            var preview = new TextBlock
            {
                Margin = new Thickness(0, 10, 0, 0),
                Foreground = AppTheme.ForegroundMutedBrush
            };
            Action refreshPreview = () =>
            {
                var value = BitsToOctal(boxes);
                preview.Text = "Codice: " + value + "  (" + OctalToSymbolic(value) + ")";
            };
            foreach (var box in boxes)
                box.Click += (s, ev) => refreshPreview();
            refreshPreview();
            root.Children.Add(preview);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var ok = new Button { Content = "OK", MinWidth = 72, Padding = new Thickness(12, 4, 12, 4), IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
            var cancel = new Button { Content = "Annulla", MinWidth = 72, Padding = new Thickness(12, 4, 12, 4), IsCancel = true };
            ok.Click += (s, ev) => window.DialogResult = true;
            AppTheme.ApplyButton(ok, ButtonRole.Primary);
            AppTheme.ApplyButton(cancel, ButtonRole.Neutral);
            GlyphButtonHelper.Set(ok, "\uE73E", "OK");
            GlyphButtonHelper.Set(cancel, "\uE711", "Annulla");
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            root.Children.Add(buttons);
            window.Content = AppTheme.WrapPopup(root);
            var result = window.ShowDialog();
            return result == true ? BitsToOctal(boxes) : null;
        }

        private static void AddPermHeader(Grid grid, int column, string text)
        {
            var lbl = new TextBlock { Text = text, Margin = new Thickness(8, 0, 8, 6), HorizontalAlignment = HorizontalAlignment.Center };
            Grid.SetRow(lbl, 0);
            Grid.SetColumn(lbl, column);
            grid.Children.Add(lbl);
        }

        private static void AddPermRow(Grid grid, int row, string label, bool[] bits, int offset, CheckBox[] boxes)
        {
            var lbl = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 12, 2) };
            Grid.SetRow(lbl, row);
            Grid.SetColumn(lbl, 0);
            grid.Children.Add(lbl);
            for (var i = 0; i < 3; i++)
            {
                var box = new CheckBox
                {
                    IsChecked = bits[offset + i],
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 2, 8, 2)
                };
                boxes[offset + i] = box;
                Grid.SetRow(box, row);
                Grid.SetColumn(box, i + 1);
                grid.Children.Add(box);
            }
        }

        private static bool[] ParsePermissionBits(string raw, string fallback)
        {
            var bits = new bool[9];
            ApplyOctal(bits, fallback);
            if (string.IsNullOrWhiteSpace(raw)) return bits;
            var text = raw.Trim();
            if (text.Length >= 9 && (text[0] == 'r' || text[0] == '-' || text[0] == 'd' || text[0] == 'l'))
            {
                var start = (text[0] == 'd' || text[0] == 'l' || text[0] == '-') && text.Length >= 10 ? 1 : 0;
                if (text.Length - start >= 9)
                {
                    var sym = text.Substring(start, 9);
                    for (var i = 0; i < 3; i++)
                    {
                        bits[i * 3] = sym[i * 3] == 'r';
                        bits[i * 3 + 1] = sym[i * 3 + 1] == 'w';
                        bits[i * 3 + 2] = sym[i * 3 + 2] == 'x' || sym[i * 3 + 2] == 's' || sym[i * 3 + 2] == 't';
                    }
                    return bits;
                }
            }
            var digits = "";
            foreach (var ch in text)
            {
                if (ch >= '0' && ch <= '7') digits += ch;
            }
            if (digits.Length >= 3)
                ApplyOctal(bits, digits.Substring(digits.Length - 3, 3));
            else if (digits.Length > 0)
                ApplyOctal(bits, digits.PadLeft(3, '0'));
            return bits;
        }

        private static void ApplyOctal(bool[] bits, string octal)
        {
            if (bits == null || bits.Length < 9) return;
            var value = (octal ?? "000").PadLeft(3, '0');
            if (value.Length > 3) value = value.Substring(value.Length - 3, 3);
            for (var g = 0; g < 3; g++)
            {
                var n = value[g] - '0';
                if (n < 0 || n > 7) n = 0;
                bits[g * 3] = (n & 4) != 0;
                bits[g * 3 + 1] = (n & 2) != 0;
                bits[g * 3 + 2] = (n & 1) != 0;
            }
        }

        private static string BitsToOctal(CheckBox[] boxes)
        {
            var chars = new char[3];
            for (var g = 0; g < 3; g++)
            {
                var n = 0;
                if (boxes[g * 3].IsChecked == true) n |= 4;
                if (boxes[g * 3 + 1].IsChecked == true) n |= 2;
                if (boxes[g * 3 + 2].IsChecked == true) n |= 1;
                chars[g] = (char)('0' + n);
            }
            return new string(chars);
        }

        private static string OctalToSymbolic(string octal)
        {
            var bits = new bool[9];
            ApplyOctal(bits, octal);
            var sb = new System.Text.StringBuilder(9);
            for (var i = 0; i < 3; i++)
            {
                sb.Append(bits[i * 3] ? 'r' : '-');
                sb.Append(bits[i * 3 + 1] ? 'w' : '-');
                sb.Append(bits[i * 3 + 2] ? 'x' : '-');
            }
            return sb.ToString();
        }

        private static Window CreateFitDialog(string title, Window owner)
        {
            var window = new Window
            {
                Title = title ?? "",
                SizeToContent = SizeToContent.WidthAndHeight,
                WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
                Owner = owner,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = System.Windows.Media.Brushes.Transparent,
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = 12
            };
            return window;
        }

        private string BuildDisconnectedStatus()
        {
            if (string.IsNullOrWhiteSpace(GetSelectedConnectionId()))
                return "Seleziona una connessione e premi Connetti.";
            return HasUsableConfig(BuildExplorerFtpConfig())
                ? "Premi Connetti."
                : "Connessione non valida (Host e Username).";
        }
    }
}
