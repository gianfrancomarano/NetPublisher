using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using NetPublisher.Models;
using NetPublisher.Services;
using NetPublisher.Themes;

namespace NetPublisher.UI
{
    /// <summary>Solo binding ai controlli già presenti nello XAML (nessuna UI a runtime).</summary>
    public sealed class FtpTabControls
    {
        public string FixedMode { get; private set; }
        public string TabTitle { get; private set; }
        public TabItem Tab { get; set; }
        public CheckBox Enabled { get; set; }
        public ComboBox Connection { get; set; }
        public Button RefreshConnection { get; set; }
        public Button SaveConnection { get; set; }
        public Button DeleteConnection { get; set; }
        public TextBox Host { get; set; }
        public TextBox Port { get; set; }
        public TextBox Username { get; set; }
        public TextBox Password { get; set; }
        public ComboBox RemotePath { get; set; }
        public Button BrowseRemote { get; set; }
        public CheckBox UseSsl { get; set; }
        public CheckBox UsePassive { get; set; }
        public CheckBox OnlyChanged { get; set; }
        public CheckBox CleanHosting { get; set; }
        public TextBox ZipFileName { get; set; }
        public TextBox Exclude { get; set; }
        public Button Transfer { get; set; }

        private ConnectionStore _connections;
        private bool _loadingConnection;
        private int _suppressDirtyDepth;
        private Action _markDirty;

        public static FtpTabControls FromDesigner(string fixedMode, string tabTitle, FtpTabDesignerRefs refs)
        {
            if (refs == null) throw new ArgumentNullException(nameof(refs));
            if (refs.Tab != null) refs.Tab.Header = tabTitle;
            return new FtpTabControls
            {
                FixedMode = fixedMode,
                TabTitle = tabTitle,
                Tab = refs.Tab,
                Enabled = refs.Enabled,
                Connection = refs.Connection,
                RefreshConnection = refs.RefreshConnection,
                SaveConnection = refs.SaveConnection,
                DeleteConnection = refs.DeleteConnection,
                Host = refs.Host,
                Port = refs.Port,
                Username = refs.Username,
                Password = refs.Password,
                RemotePath = refs.RemotePath,
                BrowseRemote = refs.BrowseRemote,
                UseSsl = refs.UseSsl,
                UsePassive = refs.UsePassive,
                OnlyChanged = refs.OnlyChanged,
                CleanHosting = refs.CleanHosting,
                ZipFileName = refs.ZipFileName,
                Exclude = refs.Exclude,
                Transfer = refs.Transfer
            };
        }

        public void AttachConnectionStore(ConnectionStore store)
        {
            _connections = store;
            if (Connection != null)
            {
                Connection.SelectionChanged -= Connection_SelectionChanged;
                Connection.SelectionChanged += Connection_SelectionChanged;
            }
            RestyleIconButtons();
            if (RefreshConnection != null)
            {
                RefreshConnection.Click -= RefreshConnection_Click;
                RefreshConnection.Click += RefreshConnection_Click;
            }
            if (BrowseRemote != null)
            {
                BrowseRemote.Click -= BrowseRemote_Click;
                BrowseRemote.Click += BrowseRemote_Click;
                BrowseRemote.Visibility = Visibility.Visible;
            }
            if (RemotePath != null)
            {
                RemotePath.IsEditable = true;
                RemotePath.IsTextSearchEnabled = true;
            }
            ReloadConnectionList(null);
            ReloadRemotePathList("/");
        }

        private void BrowseRemote_Click(object sender, RoutedEventArgs e)
        {
            var owner = OwnerWindow();
            try
            {
                if (!TryResolveFtpForBrowse(out var resolved, out var error))
                    throw new InvalidOperationException(error);
                var dlg = new FtpRemoteBrowserWindow(resolved, GetRemotePathText());
                if (owner != null) dlg.Owner = owner;
                if (dlg.ShowDialog() != true) return;
                var path = FtpConnection.NormalizeRemotePath(dlg.SelectedRemotePath);
                ReloadRemotePathList(path);
                NotifyUserProfileDirty();
            }
            catch (Exception ex)
            {
                ShowMessage(ex.Message, TabTitle + " — Sfoglia remoto", MessageBoxImage.Warning);
            }
        }

        public bool TryResolveFtpForBrowse(out FtpConfig resolved, out string error)
        {
            resolved = null;
            error = null;
            try
            {
                if (_connections == null)
                    throw new InvalidOperationException("Store connessioni non disponibile.");
                resolved = _connections.ResolveForUpload(BuildFtpConfigFromUi());
                if (string.IsNullOrWhiteSpace(resolved.RemotePath))
                    resolved.RemotePath = GetRemotePathText();
                if (string.IsNullOrWhiteSpace(resolved.Host) || string.IsNullOrWhiteSpace(resolved.Username))
                    throw new InvalidOperationException(
                        "FTP non configurato: seleziona una connessione salvata (menu Connessioni).");
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        private FtpConfig BuildFtpConfigFromUi()
        {
            var ftp = new FtpConfig { TransferMode = FixedMode };
            ftp.RemotePath = GetRemotePathText();
            ftp.ConnectionId = GetSelectedConnectionId() ?? "";
            ftp.CleanHosting = false;
            if (!string.IsNullOrWhiteSpace(ftp.ConnectionId) && _connections != null)
            {
                var conn = _connections.Get(ftp.ConnectionId);
                if (conn != null)
                {
                    conn.ApplyHostSettingsTo(ftp);
                    ftp.RemotePath = GetRemotePathText();
                }
            }
            return ftp;
        }

        private void StyleIconButton(Button btn, string glyph, string shortLabel, string tip)
        {
            if (btn == null) return;
            btn.ClearValue(Button.TagProperty);
            GlyphButtonHelper.Set(btn, glyph, shortLabel ?? "");
            AppTheme.ApplyIconButton(btn);
            btn.ToolTip = tip;
            // Allinea alla FieldCombo (28px); lo stile toolbar tree ha 32px + margine inferiore per alberi.
            btn.Height = 28;
            btn.MinHeight = 28;
            btn.MaxHeight = 28;
            btn.Padding = new Thickness(6, 2, 8, 2);
            btn.VerticalAlignment = VerticalAlignment.Center;
            btn.Margin = new Thickness(0);
        }

        private void StyleBrowseButton(Button btn, string glyph, string tip)
        {
            if (btn == null) return;
            btn.ClearValue(Button.TagProperty);
            GlyphButtonHelper.Set(btn, glyph, "");
            AppTheme.ApplyBrowseButton(btn);
            btn.ToolTip = tip;
        }

        public void RestyleIconButtons()
        {
            StyleIconButton(RefreshConnection, "\uE72C", "Aggiorna", "Aggiorna elenco connessioni salvate");
            StyleBrowseButton(BrowseRemote, "\uE8B7", "Sfoglia cartelle sul server FTP");
        }

        public void BeginSuppressDirty()
        {
            _suppressDirtyDepth++;
        }

        public void EndSuppressDirty()
        {
            if (_suppressDirtyDepth > 0) _suppressDirtyDepth--;
        }

        private bool CanNotifyDirty => _suppressDirtyDepth == 0;

        private void NotifyUserProfileDirty()
        {
            if (!CanNotifyDirty || _markDirty == null) return;
            _markDirty();
        }

        public void LoadFrom(FtpConfig ftp)
        {
            BeginSuppressDirty();
            try
            {
                LoadFromCore(ftp);
            }
            finally
            {
                EndSuppressDirty();
            }
        }

        private void LoadFromCore(FtpConfig ftp)
        {
            if (ftp == null) ftp = new FtpConfig();
            if (Enabled != null) Enabled.IsChecked = ftp.Enabled;
            if (ZipFileName != null)
                ZipFileName.Text = string.IsNullOrWhiteSpace(ftp.ZipFileNameTemplate) ? "{name}.zip" : ftp.ZipFileNameTemplate;
            Exclude.Text = JoinPatterns(ftp.ExcludePatterns);
            ReloadConnectionList(ftp.ConnectionId);
            var remote = string.IsNullOrWhiteSpace(ftp.RemotePath) ? "/" : ftp.RemotePath;
            ReloadRemotePathList(remote);
        }

        public void SaveTo(FtpConfig ftp)
        {
            if (ftp == null) return;
            ftp.RemotePath = GetRemotePathText();
            ftp.LocalPath = "";
            ftp.TransferMode = FixedMode;
            if (ZipFileName != null)
                ftp.ZipFileNameTemplate = string.IsNullOrWhiteSpace(ZipFileName.Text) ? "{name}.zip" : ZipFileName.Text.Trim();
            ftp.ExcludePatterns = ParsePatterns(Exclude.Text);
            ftp.OnlyChanged = true;
            ftp.CleanHosting = false;
            ftp.ConnectionId = GetSelectedConnectionId() ?? "";
            if (!string.IsNullOrWhiteSpace(ftp.ConnectionId))
            {
                ftp.Host = "";
                ftp.Port = 21;
                ftp.Username = "";
                ftp.Password = "";
                ftp.UseSsl = true;
                ftp.UsePassiveMode = true;
            }
        }

        public void Clear()
        {
            BeginSuppressDirty();
            try
            {
                ClearCore();
            }
            finally
            {
                EndSuppressDirty();
            }
        }

        private void ClearCore()
        {
            if (Enabled != null) Enabled.IsChecked = false;
            if (ZipFileName != null) ZipFileName.Text = "{name}.zip";
            Exclude.Text = "";
            ReloadConnectionList(null);
            ReloadRemotePathList("/");
        }

        public void WireDirty(Action markDirty)
        {
            _markDirty = markDirty;
            if (markDirty == null) return;
            RoutedEventHandler onClick = (s, e) => NotifyUserProfileDirty();
            TextChangedEventHandler onText = (s, e) =>
            {
                if (!CanNotifyDirty) return;
                var el = s as FrameworkElement;
                if (el != null && !el.IsKeyboardFocusWithin) return;
                NotifyUserProfileDirty();
            };
            SelectionChangedEventHandler onSelection = (s, e) =>
            {
                if (!CanNotifyDirty) return;
                var el = s as FrameworkElement;
                if (el != null && !el.IsKeyboardFocusWithin) return;
                NotifyUserProfileDirty();
            };
            if (Enabled != null) Enabled.Click += onClick;
            if (RemotePath != null)
            {
                RemotePath.SelectionChanged += onSelection;
                RemotePath.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, onText);
            }
            if (ZipFileName != null) ZipFileName.TextChanged += onText;
            if (Exclude != null) Exclude.TextChanged += onText;
            if (Connection != null) Connection.SelectionChanged += onSelection;
        }

        public void ReloadConnectionListFromStore()
        {
            ReloadConnectionList(GetSelectedConnectionId());
        }

        private void ReloadConnectionList(string selectId)
        {
            FillConnectionCombo(Connection, selectId);
        }

        private void FillConnectionCombo(ComboBox combo, string selectId)
        {
            if (combo == null) return;
            _loadingConnection = true;
            try
            {
                combo.Items.Clear();
                combo.Items.Add(new ConnectionItem(null, "(nessuna)"));
                if (_connections != null)
                {
                    foreach (var c in _connections.List())
                    {
                        var label = !string.IsNullOrWhiteSpace(c.Name) ? c.Name.Trim() : (c.Host ?? "").Trim();
                        if (string.IsNullOrWhiteSpace(label)) label = c.Id;
                        combo.Items.Add(new ConnectionItem(c.Id, label));
                    }
                }
                var idx = 0;
                if (!string.IsNullOrWhiteSpace(selectId))
                {
                    for (var i = 0; i < combo.Items.Count; i++)
                    {
                        var item = combo.Items[i] as ConnectionItem;
                        if (item != null && string.Equals(item.Id, selectId, StringComparison.OrdinalIgnoreCase))
                        {
                            idx = i;
                            break;
                        }
                    }
                }
                combo.SelectedIndex = idx;
            }
            finally
            {
                _loadingConnection = false;
            }
        }

        private string GetSelectedConnectionId()
        {
            return GetSelectedConnectionId(Connection);
        }

        private static string GetSelectedConnectionId(ComboBox combo)
        {
            var item = combo != null ? combo.SelectedItem as ConnectionItem : null;
            return item != null ? item.Id : null;
        }

        private void ReloadRemotePathList(string selectPath)
        {
            if (RemotePath == null) return;
            var normalized = FtpConnection.NormalizeRemotePath(selectPath);
            _loadingConnection = true;
            try
            {
                RemotePath.Items.Clear();
                RemotePath.Items.Add("/");
                if (!string.Equals(normalized, "/", StringComparison.OrdinalIgnoreCase))
                    RemotePath.Items.Add(normalized);
                RemotePath.Text = normalized;
            }
            finally
            {
                _loadingConnection = false;
            }
        }

        private string GetRemotePathText()
        {
            if (RemotePath == null) return "/";
            return FtpConnection.NormalizeRemotePath(RemotePath.Text);
        }

        private void RefreshConnection_Click(object sender, RoutedEventArgs e)
        {
            var id = GetSelectedConnectionId();
            var remote = GetRemotePathText();
            ReloadConnectionList(id);
            ReloadRemotePathList(remote);
        }

        private void Connection_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loadingConnection || _connections == null) return;
            ReloadRemotePathList(GetRemotePathText());
        }

        private Window OwnerWindow()
        {
            return Tab != null ? Window.GetWindow(Tab) : null;
        }

        private void ShowMessage(string text, string caption, MessageBoxImage icon)
        {
            var owner = OwnerWindow();
            if (owner != null)
                MessageBox.Show(owner, text, caption, MessageBoxButton.OK, icon);
            else
                MessageBox.Show(text, caption, MessageBoxButton.OK, icon);
        }

        private sealed class ConnectionItem
        {
            public string Id { get; private set; }
            public string Display { get; private set; }
            public ConnectionItem(string id, string display)
            {
                Id = id;
                Display = display ?? "";
            }
            public override string ToString() { return Display; }
        }

        private static string JoinPatterns(IEnumerable<string> patterns)
        {
            if (patterns == null) return "";
            return string.Join(Environment.NewLine, patterns.Where(p => !string.IsNullOrWhiteSpace(p)));
        }

        private static List<string> ParsePatterns(string text)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return list;
            foreach (var line in text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                var t = line.Trim();
                if (t.Length > 0) list.Add(t);
            }
            return list;
        }
    }
}
