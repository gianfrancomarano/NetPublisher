using System;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NetPublisher.Models;
using NetPublisher.Services;
using NetPublisher.Themes;

namespace NetPublisher.UI
{
    public partial class GitHubReposWindow : Window
    {
        private readonly GitConnectionStore _gitStore;
        private readonly GitHubRepoAdminService _admin = new GitHubRepoAdminService();
        private readonly ObservableCollection<GitHubRepoAdminService.RepoInfo> _repos
            = new ObservableCollection<GitHubRepoAdminService.RepoInfo>();
        private CancellationTokenSource _cts;
        private bool _busy;

        public string PreferredConnectionId { get; set; }
        public string SelectedCloneUrl { get; private set; }
        public string SelectedDefaultBranch { get; private set; }
        public bool AppliedToProfile { get; private set; }

        public GitHubReposWindow(GitConnectionStore gitStore)
        {
            InitializeComponent();
            _gitStore = gitStore ?? throw new ArgumentNullException(nameof(gitStore));
            gridRepos.ItemsSource = _repos;
            GlyphButtonHelper.Set(btnRefresh, "\uE72C", "");
            btnRefresh.Width = 32;
            btnRefresh.MinWidth = 32;
            btnRefresh.Height = 28;
            AppTheme.ApplyIconButton(btnRefresh);
            AppTheme.ApplyButton(btnDelete, ButtonRole.Danger);
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            ReloadConnections();
            await RefreshReposAsync().ConfigureAwait(true);
        }

        private void ReloadConnections()
        {
            var list = _gitStore.List();
            cmbConnection.Items.Clear();
            cmbConnection.Items.Add(new ConnItem { Id = "", Label = "(nessuna — PAT preferenze)" });
            foreach (var c in list)
            {
                var label = string.IsNullOrWhiteSpace(c.Name) ? c.Username : c.Name;
                if (string.IsNullOrWhiteSpace(label)) label = c.Id;
                cmbConnection.Items.Add(new ConnItem { Id = c.Id, Label = label });
            }

            ConnItem pick = null;
            if (!string.IsNullOrWhiteSpace(PreferredConnectionId))
            {
                pick = cmbConnection.Items.OfType<ConnItem>()
                    .FirstOrDefault(x => string.Equals(x.Id, PreferredConnectionId, StringComparison.OrdinalIgnoreCase));
            }
            if (pick == null && list.Count == 1)
                pick = cmbConnection.Items.OfType<ConnItem>().FirstOrDefault(x => x.Id == list[0].Id);
            if (pick == null)
                pick = cmbConnection.Items.OfType<ConnItem>().FirstOrDefault();
            cmbConnection.DisplayMemberPath = "Label";
            cmbConnection.SelectedItem = pick;
            cmbConnection.SelectionChanged += async (s, ev) =>
            {
                if (_busy) return;
                await RefreshReposAsync().ConfigureAwait(true);
            };
        }

        private string ResolveToken()
        {
            var item = cmbConnection.SelectedItem as ConnItem;
            if (item != null && !string.IsNullOrWhiteSpace(item.Id))
            {
                var t = _gitStore.ResolvePersonalAccessToken(item.Id);
                if (!string.IsNullOrWhiteSpace(t)) return t;
            }
            var prefs = PreferencesStore.Instance;
            if (prefs != null && prefs.Current != null
                && !string.IsNullOrWhiteSpace(prefs.Current.GitPersonalAccessToken))
                return prefs.Current.GitPersonalAccessToken.Trim();
            return "";
        }

        private async void btnRefresh_Click(object sender, RoutedEventArgs e)
        {
            await RefreshReposAsync().ConfigureAwait(true);
        }

        private async Task RefreshReposAsync()
        {
            if (_busy) return;
            var token = ResolveToken();
            if (string.IsNullOrWhiteSpace(token))
            {
                _repos.Clear();
                lblCount.Text = "0";
                SetStatus("Imposta un Personal Access Token in Connessioni → Git.");
                return;
            }

            CancelPending();
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            SetBusy(true, "Caricamento repository…");
            try
            {
                var login = await _admin.ResolveAuthenticatedLoginAsync(token, ct).ConfigureAwait(true);
                var list = await _admin.ListReposAsync(token, ct).ConfigureAwait(true);
                _repos.Clear();
                foreach (var r in list.OrderBy(x => x.FullName, StringComparer.OrdinalIgnoreCase))
                    _repos.Add(r);
                lblCount.Text = _repos.Count + " repo · @" + login;
                SetStatus("Elenco aggiornato.");
                UpdateVisibilityButtonLabel();
            }
            catch (OperationCanceledException)
            {
                SetStatus("Operazione annullata.");
            }
            catch (Exception ex)
            {
                SetStatus(ex.Message);
                MessageBox.Show(this, ex.Message, "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SetBusy(false, null);
            }
        }

        private async void btnCreate_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            var token = ResolveToken();
            if (string.IsNullOrWhiteSpace(token))
            {
                MessageBox.Show(this, "Imposta un Personal Access Token in Connessioni → Git.",
                    "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var name = (txtNewName.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show(this, "Indica il nome del nuovo repository.",
                    "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Information);
                txtNewName.Focus();
                return;
            }
            var newDescription = (txtNewDescription.Text ?? "").Trim();
            if (string.IsNullOrWhiteSpace(newDescription))
            {
                MessageBox.Show(this, "La descrizione del repository è obbligatoria.",
                    "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Information);
                txtNewDescription.Focus();
                return;
            }

            CancelPending();
            _cts = new CancellationTokenSource();
            GitHubRepoAdminService.RepoInfo created = null;
            SetBusy(true, "Creazione " + name + "…");
            try
            {
                created = await _admin.CreateRepoAsync(
                    token, name, newDescription,
                    chkPrivate.IsChecked == true, _cts.Token).ConfigureAwait(true);
                txtNewName.Text = "";
                txtNewDescription.Text = "";
            }
            catch (OperationCanceledException)
            {
                SetStatus("Creazione annullata.");
                return;
            }
            catch (Exception ex)
            {
                SetStatus(ex.Message);
                MessageBox.Show(this, ex.Message, "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            finally
            {
                SetBusy(false, null);
            }

            await RefreshReposAsync().ConfigureAwait(true);
            if (created != null)
            {
                SelectByCloneUrl(created.CloneUrl);
                SetStatus("Creato: " + created.FullName);
            }
        }

        private async void btnRename_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            var selected = gridRepos.SelectedItem as GitHubRepoAdminService.RepoInfo;
            if (selected == null)
            {
                MessageBox.Show(this, "Seleziona un repository da rinominare.",
                    "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var token = ResolveToken();
            if (string.IsNullOrWhiteSpace(token))
            {
                MessageBox.Show(this, "Imposta un Personal Access Token in Connessioni → Git.",
                    "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string owner, current;
            GitHubRepoAdminService.ParseOwnerRepo(selected.FullName, out owner, out current);
            if (string.IsNullOrWhiteSpace(owner))
                owner = selected.FullName.Split('/')[0];
            if (string.IsNullOrWhiteSpace(current))
                current = selected.Name;

            var input = PromptText("Rinomina repository",
                "Nuovo nome per «" + selected.FullName + "»:", current, multiline: false);
            if (input == null) return;
            var newName = input.Trim();
            if (string.IsNullOrWhiteSpace(newName) || string.Equals(newName, current, StringComparison.Ordinal))
                return;

            CancelPending();
            _cts = new CancellationTokenSource();
            GitHubRepoAdminService.RepoInfo renamed = null;
            SetBusy(true, "Rinomina…");
            try
            {
                renamed = await _admin.RenameRepoAsync(token, owner, current, newName, _cts.Token)
                    .ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                SetStatus("Rinomina annullata.");
                return;
            }
            catch (Exception ex)
            {
                SetStatus(ex.Message);
                MessageBox.Show(this, ex.Message, "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            finally
            {
                SetBusy(false, null);
            }

            await RefreshReposAsync().ConfigureAwait(true);
            if (renamed != null)
            {
                SelectByCloneUrl(renamed.CloneUrl);
                SetStatus("Rinominato: " + renamed.FullName);
            }
        }

        private async void btnDescription_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            var selected = gridRepos.SelectedItem as GitHubRepoAdminService.RepoInfo;
            if (selected == null)
            {
                MessageBox.Show(this, "Seleziona un repository per modificarne la descrizione.",
                    "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var token = ResolveToken();
            if (string.IsNullOrWhiteSpace(token))
            {
                MessageBox.Show(this, "Imposta un Personal Access Token in Connessioni → Git.",
                    "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            string owner, name;
            GitHubRepoAdminService.ParseOwnerRepo(selected.FullName, out owner, out name);
            if (string.IsNullOrWhiteSpace(owner))
                owner = selected.FullName.Split('/')[0];
            if (string.IsNullOrWhiteSpace(name))
                name = selected.Name;

            var input = PromptText("Descrizione repository",
                "Descrizione (About) di «" + selected.FullName + "» su GitHub (obbligatoria):",
                selected.Description ?? "", multiline: true);
            if (input == null) return;
            var description = input.Trim();
            if (string.IsNullOrWhiteSpace(description))
            {
                MessageBox.Show(this, "La descrizione del repository è obbligatoria.",
                    "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (string.Equals(description, (selected.Description ?? "").Trim(), StringComparison.Ordinal))
                return;

            CancelPending();
            _cts = new CancellationTokenSource();
            GitHubRepoAdminService.RepoInfo updated = null;
            SetBusy(true, "Aggiornamento descrizione…");
            try
            {
                updated = await _admin.UpdateDescriptionAsync(token, owner, name, description, _cts.Token)
                    .ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                SetStatus("Descrizione annullata.");
                return;
            }
            catch (Exception ex)
            {
                SetStatus(ex.Message);
                MessageBox.Show(this, ex.Message, "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            finally
            {
                SetBusy(false, null);
            }

            await RefreshReposAsync().ConfigureAwait(true);
            if (updated != null)
            {
                SelectByCloneUrl(updated.CloneUrl);
                SetStatus("Descrizione aggiornata: " + updated.FullName);
            }
        }

        private void gridRepos_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateVisibilityButtonLabel();
        }

        private void UpdateVisibilityButtonLabel()
        {
            var selected = gridRepos.SelectedItem as GitHubRepoAdminService.RepoInfo;
            if (selected == null)
            {
                txtVisibilityLabel.Text = "Cambia visibilità";
                btnVisibility.ToolTip = "Seleziona un repository, poi cambia pubblico ↔ privato.";
                return;
            }
            if (selected.Private)
            {
                txtVisibilityLabel.Text = "Rendi pubblico";
                btnVisibility.ToolTip = "Rende pubblico «" + selected.FullName
                    + "»: chiunque può vederlo su GitHub.";
            }
            else
            {
                txtVisibilityLabel.Text = "Rendi privato";
                btnVisibility.ToolTip = "Rende privato «" + selected.FullName
                    + "»: solo tu e i collaboratori.";
            }
        }

        private async void btnVisibility_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            var selected = gridRepos.SelectedItem as GitHubRepoAdminService.RepoInfo;
            if (selected == null)
            {
                MessageBox.Show(this, "Seleziona un repository.",
                    "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var token = ResolveToken();
            if (string.IsNullOrWhiteSpace(token))
            {
                MessageBox.Show(this, "Imposta un Personal Access Token in Connessioni → Git.",
                    "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var makePrivate = !selected.Private;
            var confirm = MessageBox.Show(this,
                makePrivate
                    ? "Rendere privato «" + selected.FullName + "»?\n\nSolo tu e i collaboratori potranno vederlo."
                    : "Rendere pubblico «" + selected.FullName + "»?\n\nChiunque su Internet potrà vedere il codice e le Release.",
                "Visibilità repository",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes) return;

            string owner, name;
            GitHubRepoAdminService.ParseOwnerRepo(selected.FullName, out owner, out name);
            if (string.IsNullOrWhiteSpace(name)) name = selected.Name;

            CancelPending();
            _cts = new CancellationTokenSource();
            GitHubRepoAdminService.RepoInfo updated = null;
            SetBusy(true, makePrivate ? "Rendi privato…" : "Rendi pubblico…");
            try
            {
                updated = await _admin.SetVisibilityAsync(token, owner, name, makePrivate, _cts.Token)
                    .ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                SetStatus("Operazione annullata.");
                return;
            }
            catch (Exception ex)
            {
                SetStatus(ex.Message);
                MessageBox.Show(this, ex.Message, "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            finally
            {
                SetBusy(false, null);
            }

            var cloneUrl = updated != null ? updated.CloneUrl : selected.CloneUrl;
            await RefreshReposAsync().ConfigureAwait(true);
            SelectByCloneUrl(cloneUrl);
            UpdateVisibilityButtonLabel();
            if (updated != null)
            {
                SetStatus((updated.Private ? "Ora privato: " : "Ora pubblico: ") + updated.FullName
                    + (string.IsNullOrWhiteSpace(updated.HtmlUrl) ? "" : " — " + updated.HtmlUrl));
            }
        }

        private async void btnDelete_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            var selected = gridRepos.SelectedItem as GitHubRepoAdminService.RepoInfo;
            if (selected == null)
            {
                MessageBox.Show(this, "Seleziona un repository da eliminare.",
                    "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var token = ResolveToken();
            if (string.IsNullOrWhiteSpace(token))
            {
                MessageBox.Show(this, "Imposta un Personal Access Token in Connessioni → Git.",
                    "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var confirm = MessageBox.Show(this,
                "Eliminare definitivamente «" + selected.FullName + "» su GitHub?\n\nOperazione irreversibile.",
                "Repository GitHub", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes) return;

            string owner, name;
            GitHubRepoAdminService.ParseOwnerRepo(selected.FullName, out owner, out name);
            if (string.IsNullOrWhiteSpace(name)) name = selected.Name;

            CancelPending();
            _cts = new CancellationTokenSource();
            var deletedName = selected.FullName;
            SetBusy(true, "Eliminazione…");
            try
            {
                await _admin.DeleteRepoAsync(token, owner, name, _cts.Token).ConfigureAwait(true);
            }
            catch (OperationCanceledException)
            {
                SetStatus("Eliminazione annullata.");
                return;
            }
            catch (Exception ex)
            {
                SetStatus(ex.Message);
                MessageBox.Show(this, ex.Message, "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            finally
            {
                SetBusy(false, null);
            }

            await RefreshReposAsync().ConfigureAwait(true);
            SetStatus("Eliminato: " + deletedName);
        }

        private void btnUse_Click(object sender, RoutedEventArgs e)
        {
            ApplySelected();
        }

        private void gridRepos_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            ApplySelected();
        }

        private void ApplySelected()
        {
            var selected = gridRepos.SelectedItem as GitHubRepoAdminService.RepoInfo;
            if (selected == null || string.IsNullOrWhiteSpace(selected.CloneUrl))
            {
                MessageBox.Show(this, "Seleziona un repository.",
                    "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (string.IsNullOrWhiteSpace(selected.Description))
            {
                MessageBox.Show(this,
                    "La descrizione del repository è obbligatoria.\n"
                    + "Seleziona il repo e premi «Descrizione» prima di usarlo in scheda Git.",
                    "Repository GitHub", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            SelectedCloneUrl = selected.CloneUrl.Trim();
            SelectedDefaultBranch = string.IsNullOrWhiteSpace(selected.DefaultBranch)
                ? "main"
                : selected.DefaultBranch.Trim();
            AppliedToProfile = true;
            DialogResult = true;
            Close();
        }

        private void btnClose_Click(object sender, RoutedEventArgs e)
        {
            CancelPending();
            DialogResult = AppliedToProfile;
            Close();
        }

        private void SelectByCloneUrl(string cloneUrl)
        {
            if (string.IsNullOrWhiteSpace(cloneUrl)) return;
            var match = _repos.FirstOrDefault(r =>
                string.Equals(r.CloneUrl, cloneUrl, StringComparison.OrdinalIgnoreCase));
            if (match != null)
            {
                gridRepos.SelectedItem = match;
                gridRepos.ScrollIntoView(match);
            }
        }

        private void SetBusy(bool busy, string status)
        {
            _busy = busy;
            btnRefresh.IsEnabled = !busy;
            btnCreate.IsEnabled = !busy;
            btnRename.IsEnabled = !busy;
            btnVisibility.IsEnabled = !busy;
            btnDelete.IsEnabled = !busy;
            btnUse.IsEnabled = !busy;
            cmbConnection.IsEnabled = !busy;
            if (!string.IsNullOrWhiteSpace(status))
                lblStatus.Text = status;
        }

        private void SetStatus(string text)
        {
            lblStatus.Text = string.IsNullOrWhiteSpace(text) ? "—" : text;
        }

        private void CancelPending()
        {
            try { _cts?.Cancel(); } catch { /* ignore */ }
            try { _cts?.Dispose(); } catch { /* ignore */ }
            _cts = null;
        }

        private string PromptText(string title, string prompt, string initial, bool multiline)
        {
            var dlg = new Window
            {
                Title = title,
                Owner = this,
                Width = multiline ? 520 : 420,
                Height = multiline ? 260 : 160,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = multiline ? ResizeMode.CanResize : ResizeMode.NoResize,
                MinWidth = 360,
                MinHeight = multiline ? 200 : 140,
                ShowInTaskbar = false,
                Background = Background,
                Foreground = Foreground
            };
            var panel = new DockPanel { Margin = new Thickness(12) };
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0)
            };
            DockPanel.SetDock(buttons, Dock.Bottom);
            var ok = new Button { Content = "OK", MinWidth = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = "Annulla", MinWidth = 80, IsCancel = true };
            string result = null;
            var box = new TextBox
            {
                Text = initial ?? "",
                AcceptsReturn = multiline,
                TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
                VerticalScrollBarVisibility = multiline ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled,
                MinHeight = multiline ? 100 : 24
            };
            ok.Click += (s, e) => { result = box.Text; dlg.DialogResult = true; dlg.Close(); };
            cancel.Click += (s, e) => { dlg.DialogResult = false; dlg.Close(); };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);
            panel.Children.Add(buttons);
            var body = new DockPanel();
            var caption = new TextBlock
            {
                Text = prompt,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 8)
            };
            DockPanel.SetDock(caption, Dock.Top);
            body.Children.Add(caption);
            body.Children.Add(box);
            panel.Children.Add(body);
            dlg.Content = panel;
            dlg.Loaded += (s, e) => { box.Focus(); box.SelectAll(); };
            return dlg.ShowDialog() == true ? result : null;
        }

        private sealed class ConnItem
        {
            public string Id { get; set; }
            public string Label { get; set; }
        }
    }
}
