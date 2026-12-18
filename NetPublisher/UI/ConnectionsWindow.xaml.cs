using System;
using System.Diagnostics;
using System.Globalization;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using NetPublisher.Models;
using NetPublisher.Services;
using NetPublisher.Themes;

namespace NetPublisher.UI
{
    public partial class ConnectionsWindow : Window
    {
        private readonly ConnectionStore _ftpStore;
        private readonly GitConnectionStore _gitStore;
        private bool _loadingFtp;
        private bool _loadingGit;
        private string _ftpEditId;
        private string _gitEditId;

        public string InitialTab { get; set; } = ConnectionsWindowTabs.Ftp;
        public bool DataChanged { get; private set; }

        public ConnectionsWindow(ConnectionStore ftpStore, GitConnectionStore gitStore)
        {
            InitializeComponent();
            _ftpStore = ftpStore ?? throw new ArgumentNullException(nameof(ftpStore));
            _gitStore = gitStore ?? throw new ArgumentNullException(nameof(gitStore));
            StyleActionIconButton(btnFtpNew, "\uE710", "Nuova connessione");
            StyleActionIconButton(btnFtpSave, "\uE74E", "Salva connessione", primary: true);
            StyleActionIconButton(btnFtpDelete, "\uE74D", "Elimina connessione", danger: true);
            StyleActionIconButton(btnGitNew, "\uE710", "Nuova connessione");
            StyleActionIconButton(btnGitSave, "\uE74E", "Salva connessione", primary: true);
            StyleActionIconButton(btnGitDelete, "\uE74D", "Elimina connessione", danger: true);
            StyleRefreshButton(btnFtpRefreshList);
            StyleRefreshButton(btnGitRefreshList);
            Loaded += ConnectionsWindow_Loaded;
        }

        private void ConnectionsWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (string.Equals(InitialTab, ConnectionsWindowTabs.Git, StringComparison.OrdinalIgnoreCase))
                tabsConnections.SelectedItem = tabGit;
            else
                tabsConnections.SelectedItem = tabFtp;
            ReloadFtpList(null);
            ReloadGitList(null);
            cmbFtpConnections.SelectionChanged += (s, ev) => LoadFtpSelection();
            cmbGitConnections.SelectionChanged += (s, ev) => LoadGitSelection();
        }

        private static void StyleRefreshButton(Button btn)
        {
            StyleActionIconButton(btn, "\uE72C", "Aggiorna elenco");
        }

        private static void StyleActionIconButton(Button btn, string glyph, string tip, bool danger = false, bool primary = false)
        {
            if (btn == null) return;
            btn.ClearValue(Button.TagProperty);
            GlyphButtonHelper.Set(btn, glyph, "");
            if (danger)
                AppTheme.ApplyButton(btn, ButtonRole.Danger);
            else if (primary)
                AppTheme.ApplyButton(btn, ButtonRole.Primary);
            else
                AppTheme.ApplyIconButton(btn);
            btn.ToolTip = tip;
            btn.Height = 28;
            btn.MinHeight = 28;
            btn.MaxHeight = 28;
            btn.Width = 32;
            btn.MinWidth = 32;
            btn.MaxWidth = 32;
            btn.Padding = new Thickness(0);
        }

        private void btnClose_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = DataChanged;
            Close();
        }

        private void btnGitRepos_Click(object sender, RoutedEventArgs e)
        {
            var preferred = GetSelectedGitId();
            var dlg = new GitHubReposWindow(_gitStore)
            {
                Owner = this,
                PreferredConnectionId = preferred
            };
            dlg.ShowDialog();
        }

        #region FTP
        private void btnFtpRefreshList_Click(object sender, RoutedEventArgs e)
        {
            ReloadFtpList(GetSelectedFtpId());
        }

        private void btnFtpNew_Click(object sender, RoutedEventArgs e)
        {
            _ftpEditId = null;
            txtFtpHost.Text = "";
            txtFtpPort.Text = "21";
            txtFtpUser.Text = "";
            txtFtpPassword.Password = "";
            chkFtpSsl.IsChecked = true;
            chkFtpPassive.IsChecked = true;
            chkFtpCleanHosting.IsChecked = false;
            cmbFtpConnections.SelectedIndex = 0;
        }

        private void btnFtpSave_Click(object sender, RoutedEventArgs e)
        {
            var host = (txtFtpHost.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(host))
            {
                MessageBox.Show(this, "Host obbligatorio.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var name = PromptName(string.IsNullOrWhiteSpace(host) ? "Nuova FTP" : host);
            if (name == null) return;
            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show(this, "Nome obbligatorio.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            FtpConnection conn = null;
            if (!string.IsNullOrWhiteSpace(_ftpEditId))
                conn = _ftpStore.Get(_ftpEditId);
            if (conn == null)
                conn = FtpConnection.CreateNew(name.Trim());
            conn.Name = name.Trim();
            conn.Host = host;
            conn.Port = ParsePort(txtFtpPort.Text);
            conn.Username = (txtFtpUser.Text ?? "").Trim();
            conn.Password = txtFtpPassword.Password ?? "";
            conn.UseSsl = chkFtpSsl.IsChecked == true;
            conn.UsePassiveMode = chkFtpPassive.IsChecked != false;
            conn.CleanHosting = chkFtpCleanHosting.IsChecked == true;
            _ftpStore.Upsert(conn);
            _ftpEditId = conn.Id;
            DataChanged = true;
            ReloadFtpList(conn.Id);
            MessageBox.Show(this, "Connessione FTP salvata.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void btnFtpDelete_Click(object sender, RoutedEventArgs e)
        {
            var id = GetSelectedFtpId();
            if (string.IsNullOrWhiteSpace(id))
            {
                MessageBox.Show(this, "Seleziona una connessione da eliminare.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var conn = _ftpStore.Get(id);
            var label = conn != null ? conn.Name : id;
            if (MessageBox.Show(this, "Eliminare «" + label + "»?", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            _ftpStore.Delete(id);
            DataChanged = true;
            _ftpEditId = null;
            ReloadFtpList(null);
            btnFtpNew_Click(sender, e);
        }

        private void ReloadFtpList(string selectId)
        {
            _loadingFtp = true;
            try
            {
                cmbFtpConnections.Items.Clear();
                cmbFtpConnections.Items.Add(new ConnectionListItem(null, "(nessuna)"));
                foreach (var c in _ftpStore.List())
                {
                    var label = !string.IsNullOrWhiteSpace(c.Name) ? c.Name.Trim() : (c.Host ?? "").Trim();
                    if (string.IsNullOrWhiteSpace(label)) label = c.Id;
                    cmbFtpConnections.Items.Add(new ConnectionListItem(c.Id, label));
                }
                var idx = 0;
                if (!string.IsNullOrWhiteSpace(selectId))
                {
                    for (var i = 0; i < cmbFtpConnections.Items.Count; i++)
                    {
                        var item = cmbFtpConnections.Items[i] as ConnectionListItem;
                        if (item != null && string.Equals(item.Id, selectId, StringComparison.OrdinalIgnoreCase))
                        {
                            idx = i;
                            break;
                        }
                    }
                }
                cmbFtpConnections.SelectedIndex = idx;
            }
            finally
            {
                _loadingFtp = false;
            }
            LoadFtpSelection();
        }

        private void LoadFtpSelection()
        {
            if (_loadingFtp) return;
            var id = GetSelectedFtpId();
            _ftpEditId = id;
            if (string.IsNullOrWhiteSpace(id))
            {
                txtFtpHost.Text = "";
                txtFtpPort.Text = "21";
                txtFtpUser.Text = "";
                txtFtpPassword.Password = "";
                chkFtpSsl.IsChecked = true;
                chkFtpPassive.IsChecked = true;
                chkFtpCleanHosting.IsChecked = false;
                return;
            }
            var conn = _ftpStore.Get(id);
            if (conn == null) return;
            txtFtpHost.Text = conn.Host ?? "";
            txtFtpPort.Text = (conn.Port <= 0 ? 21 : conn.Port).ToString(CultureInfo.InvariantCulture);
            txtFtpUser.Text = conn.Username ?? "";
            txtFtpPassword.Password = conn.Password ?? "";
            chkFtpSsl.IsChecked = conn.UseSsl;
            chkFtpPassive.IsChecked = conn.UsePassiveMode;
            chkFtpCleanHosting.IsChecked = conn.CleanHosting;
        }

        private string GetSelectedFtpId()
        {
            var item = cmbFtpConnections.SelectedItem as ConnectionListItem;
            return item != null ? item.Id : null;
        }
        #endregion

        #region Git
        private async void btnGitVerifyAuth_Click(object sender, RoutedEventArgs e)
        {
            var pat = (txtGitPat.Password ?? "").Trim();
            if (string.IsNullOrWhiteSpace(pat))
            {
                MessageBox.Show(this,
                    "Inserisci il Personal Access Token GitHub, poi riprova.\n"
                    + "Su un altro PC le credenziali non sono trasferite automaticamente: vanno reinserite qui.",
                    "Verifica GitHub",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
            btnGitVerifyAuth.IsEnabled = false;
            lblGitAuthStatus.Text = "Verifica in corso…";
            try
            {
                var login = await new GitHubRepoAdminService()
                    .ResolveAuthenticatedLoginAsync(pat, CancellationToken.None)
                    .ConfigureAwait(true);
                if (string.IsNullOrWhiteSpace(txtGitUser.Text))
                    txtGitUser.Text = login;
                lblGitAuthStatus.Text = "OK — autenticato come @" + login + " su questa postazione.";
                MessageBox.Show(this,
                    "Autenticazione GitHub riuscita.\nAccount: @" + login + "\n\nSalva la connessione se non l'hai ancora fatto.",
                    "Verifica GitHub",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                lblGitAuthStatus.Text = "Autenticazione fallita.";
                MessageBox.Show(this,
                    "GitHub ha rifiutato le credenziali.\n" + ex.Message
                    + "\n\nControlla il PAT (scope repo) oppure creane uno nuovo.",
                    "Verifica GitHub",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            finally
            {
                btnGitVerifyAuth.IsEnabled = true;
            }
        }

        private void btnGitOpenTokenHelp_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "https://github.com/settings/tokens",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "GitHub", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void btnGitRefreshList_Click(object sender, RoutedEventArgs e)
        {
            ReloadGitList(GetSelectedGitId());
        }

        private void btnGitNew_Click(object sender, RoutedEventArgs e)
        {
            _gitEditId = null;
            txtGitName.Text = "";
            txtGitUser.Text = "";
            txtGitPat.Password = "";
            cmbGitConnections.SelectedIndex = 0;
        }

        private void btnGitSave_Click(object sender, RoutedEventArgs e)
        {
            var name = (txtGitName.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(name))
                name = PromptName("Nuova Git");
            if (name == null) return;
            name = name.Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show(this, "Nome obbligatorio.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            GitConnection conn = null;
            if (!string.IsNullOrWhiteSpace(_gitEditId))
                conn = _gitStore.Get(_gitEditId);
            if (conn == null)
                conn = GitConnection.CreateNew(name);
            conn.Name = name;
            conn.Username = (txtGitUser.Text ?? "").Trim();
            conn.PersonalAccessToken = txtGitPat.Password ?? "";
            _gitStore.Upsert(conn);
            _gitEditId = conn.Id;
            DataChanged = true;
            ReloadGitList(conn.Id);
            MessageBox.Show(this, "Connessione Git salvata.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void btnGitDelete_Click(object sender, RoutedEventArgs e)
        {
            var id = GetSelectedGitId();
            if (string.IsNullOrWhiteSpace(id))
            {
                MessageBox.Show(this, "Seleziona una connessione da eliminare.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var conn = _gitStore.Get(id);
            var label = conn != null ? conn.Name : id;
            if (MessageBox.Show(this, "Eliminare «" + label + "»?", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;
            _gitStore.Delete(id);
            DataChanged = true;
            _gitEditId = null;
            ReloadGitList(null);
            btnGitNew_Click(sender, e);
        }

        private void ReloadGitList(string selectId)
        {
            _loadingGit = true;
            try
            {
                cmbGitConnections.Items.Clear();
                cmbGitConnections.Items.Add(new ConnectionListItem(null, "(nessuna)"));
                foreach (var c in _gitStore.List())
                {
                    var label = !string.IsNullOrWhiteSpace(c.Name) ? c.Name.Trim() : (c.Username ?? "").Trim();
                    if (string.IsNullOrWhiteSpace(label)) label = c.Id;
                    cmbGitConnections.Items.Add(new ConnectionListItem(c.Id, label));
                }
                var idx = 0;
                if (!string.IsNullOrWhiteSpace(selectId))
                {
                    for (var i = 0; i < cmbGitConnections.Items.Count; i++)
                    {
                        var item = cmbGitConnections.Items[i] as ConnectionListItem;
                        if (item != null && string.Equals(item.Id, selectId, StringComparison.OrdinalIgnoreCase))
                        {
                            idx = i;
                            break;
                        }
                    }
                }
                cmbGitConnections.SelectedIndex = idx;
            }
            finally
            {
                _loadingGit = false;
            }
            LoadGitSelection();
        }

        private void LoadGitSelection()
        {
            if (_loadingGit) return;
            var id = GetSelectedGitId();
            _gitEditId = id;
            if (string.IsNullOrWhiteSpace(id))
            {
                txtGitName.Text = "";
                txtGitUser.Text = "";
                txtGitPat.Password = "";
                return;
            }
            var conn = _gitStore.Get(id);
            if (conn == null) return;
            txtGitName.Text = conn.Name ?? "";
            txtGitUser.Text = conn.Username ?? "";
            txtGitPat.Password = conn.PersonalAccessToken ?? "";
        }

        private string GetSelectedGitId()
        {
            var item = cmbGitConnections.SelectedItem as ConnectionListItem;
            return item != null ? item.Id : null;
        }
        #endregion

        private static int ParsePort(string text)
        {
            int value;
            if (int.TryParse((text ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value)
                && value >= 1 && value <= 65535)
                return value;
            return 21;
        }

        private string PromptName(string initial)
        {
            var dlg = new Window
            {
                Title = "Nome connessione",
                SizeToContent = SizeToContent.WidthAndHeight,
                MinWidth = 320,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = System.Windows.Media.Brushes.Transparent,
                FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                FontSize = 12
            };
            var panel = new StackPanel { MinWidth = 280 };
            panel.Children.Add(new TextBlock { Text = "Nome visualizzato:", Margin = new Thickness(0, 0, 0, 6) });
            var box = new TextBox { Text = initial ?? "" };
            panel.Children.Add(box);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var ok = new Button { Content = "OK", Width = 80, Margin = new Thickness(0, 0, 6, 0), IsDefault = true };
            var cancel = new Button { Content = "Annulla", Width = 80, IsCancel = true };
            ok.Click += (s, ev) => { dlg.DialogResult = true; dlg.Close(); };
            AppTheme.ApplyButton(ok, ButtonRole.Primary);
            AppTheme.ApplyButton(cancel, ButtonRole.Neutral);
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            dlg.Content = AppTheme.WrapPopup(panel);
            box.Focus();
            box.SelectAll();
            return dlg.ShowDialog() == true ? box.Text : null;
        }
    }
}
