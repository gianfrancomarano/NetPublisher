using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Threading;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Documents;
using System.Windows.Media;
using CheckUpdate;
using NetPublisher.Models;
using NetPublisher.Services;
using NetPublisher.Themes;
using NetPublisher.UI;
using CustomWPFControls.Controls;
using CustomWPFControls;

namespace NetPublisher
{
    /// <summary>Finestra principale per profili, pubblicazione e licenza SoftStore.</summary>
    public partial class MainWindow : ThemedWindow
    {
        private readonly ProfileStore _store;
        private readonly PreferencesStore _preferences;
        private readonly WorkflowService _workflow;
        private readonly ConnectionStore _connections;
        private readonly GitConnectionStore _gitConnections;
        private readonly GitPublishService _git;
        private readonly ReadmeAiService _readmeAi;
        private readonly ProfileUiCoordinator _profileUi = new ProfileUiCoordinator();
        private readonly OperationCoordinator _operations = new OperationCoordinator();
        private ProfileFormRefs _profileForm;
        private ProfileBindHooks _profileBindHooks;
        private OperationUiTargets _operationTargets;
        private SolutionProfile _current
        {
            get => _profileUi.Current;
            set => _profileUi.Current = value;
        }
        private ProcessProgress _progress;
        private readonly ObservableCollection<CopyTarget> _copyTargets = new ObservableCollection<CopyTarget>();
        private FtpExplorerWindow _ftpExplorerWindow;
        private bool _mainSplitRestored;
        private FtpTabPair _ftpTabs = new FtpTabPair();
        private bool _gitHubRemoteComboBusy;
        private bool _gitHubRemoteComboSuppress;
        private readonly GitHubRepoAdminService _gitHubRepos = new GitHubRepoAdminService();

        public MainWindow()
        {
            InitializeComponent();
            _store = new ProfileStore();
            _preferences = new PreferencesStore();
            PreferencesStore.SetInstance(_preferences);
            _preferences.Reload();
            _workflow = new WorkflowService();
            _connections = new ConnectionStore();
            _gitConnections = new GitConnectionStore();
            GitConnectionStore.SetInstance(_gitConnections);
            _git = new GitPublishService();
            _readmeAi = new ReadmeAiService();
            SetupFtpTabs();
            gridCopyTargets.ItemsSource = _copyTargets;
            DataGridColumnLayout.Track(gridCopyTargets, "MainWindow.gridCopyTargets");
        }

        private ProfileFormRefs BuildProfileFormRefs()
        {
            return new ProfileFormRefs
            {
                TxtSolutionPath = txtSolutionPath,
                CmbSolutions = cmbSolutions,  
                TxtPublishPath = txtPublishPath,
                TxtGitRepo = txtGitRepo,
                TxtGitRemoteUrl = txtGitRemoteUrl,
                TxtGitRemote = txtGitRemote,
                TxtGitBranch = txtGitBranch,
                ChkGitSources = chkGitSources,
                ChkGitRelease = chkGitRelease,
                ChkGitCommit = chkGitCommit,
                ChkGitPush = chkGitPush,
                ChkGitTag = chkGitTag,
                TxtGitCommitMsg = txtGitCommitMsg,
                TxtGitTagPrefix = txtGitTagPrefix,
                CmbGitConnection = cmbGitConnection,
                LblGitStatus = lblGitStatus,
                ChkShowTabCompleto = chkShowTabCompleto,
                ChkShowTabCompresso = chkShowTabCompresso,
                ChkShowTabGit = chkShowTabGit,
                ChkShowTabCopia = chkShowTabCopia
            };
        }

        private ProfileBindHooks BuildProfileBindHooks()
        {
            return new ProfileBindHooks
            {
                RefreshPublishProjectCombo = RefreshPublishProjectCombo,
                RefreshPublishProfileCombo = RefreshPublishProfileCombo,
                RefreshPublishPathFromSolution = RefreshPublishPathFromSolution,
                RefreshReadmeLinks = RefreshReadmeLinks,
                RefreshFtpExplorerConnectState = RefreshFtpExplorerConnectState,
                RefreshGitConnections = ReloadGitConnectionCombo,
                RefreshGitStatusUiAsync = () => RefreshGitStatusUiAsync(silent: true),
                GetProfileJsonPath = () => _current != null ? _store.GetProfilePath(_current.SolutionName) : "",
                ApplyTabVisibility = ApplyTabVisibilityAndSelectFirstVisibleTab,
                LoadCopyGrid = LoadCopyGrid
            };
        }

        private OperationUiTargets BuildOperationUiTargets()
        {
            return new OperationUiTargets
            {
                BtnRunWorkflow = btnRunWorkflow,
                BtnPublishProject = btnPublishProject,
                BtnManageReadme = btnManageReadme,
                FtpTabs = _ftpTabs,
                BtnGitDistribute = btnGitDistribute,
                BtnDistributeCopy = btnDistributeCopy,
                BtnFtpOrphans = btnFtpOrphans,
                BtnFtpZipOrphans = btnFtpZipOrphans,
                BtnGitOrphans = btnGitOrphans,
                BtnGitInit = btnGitInit,
                BtnGitRemove = btnGitRemove,
                BtnGitRemote = btnGitRemote,
                BtnGitUpdate = btnGitUpdate,
                BtnGitStatus = btnGitStatus,
                BtnDeleteProfile = btnDeleteProfile,
                MnuDeleteProfile = mnuDeleteProfile,
                BtnPublishToSite = btnPublishToSite,
                BtnClearSnapshot = btnClearSnapshot,
                BtnSave = btnSave,
                BtnSaveAs = btnSaveAs,
                BtnOpenInVisualStudio = btnOpenInVisualStudio
            };
        }

        private void btnClearLog_Click(object sender, RoutedEventArgs e)
        {
            txtLog.Document.Blocks.Clear();
            SetStatusReady("Log pulito");
        }

        private void btnClearSnapshot_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null || string.IsNullOrWhiteSpace(_current.SolutionName))
            {
                MessageBox.Show(this, "Nessun profilo attivo. Seleziona una soluzione.", "Pulisci snapshot",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (_operations.WorkflowRunning)
            {
                MessageBox.Show(this, "Attendi la fine dell'operazione in corso.", "Pulisci snapshot",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var name = _current.SolutionName.Trim();
            var ask = MessageBox.Show(this,
                "Eliminare gli snapshot FTP locali del profilo «" + name + "»?\n\nIl prossimo trasferimento farà un upload completo.",
                "Pulisci snapshot",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);
            if (ask != MessageBoxResult.Yes) return;
            try
            {
                var deleted = new TransferSnapshotStore().DeleteByProfile(name);
                Log("Snapshot locale rimosso: " + name + " (" + deleted + " riferimenti). Il prossimo FTP sarà upload completo.");
                SetStatusReady("Snapshot pulito");
            }
            catch (Exception ex)
            {
                LogError("ERRORE pulizia snapshot: " + ex.Message);
                MessageBox.Show(this, ex.Message, "Pulisci snapshot", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>Inizializza la finestra, la barra di avanzamento e il profilo attivo.</summary>
        private void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            if (_store == null) return;
            if (_progress != null) return;
            _progress = new ProcessProgress(operationStatus, SetIdleStatusText, (msg, isError) =>
            {
                if (isError) LogError(msg);
                else Log(msg);
            });
            _profileUi.ConfigureSaveBadge(pnlProfileSaveBadge, lblProfileSaveBadge);
            _profileForm = BuildProfileFormRefs();
            _profileBindHooks = BuildProfileBindHooks();
            _operationTargets = BuildOperationUiTargets();
            ApplyAppIcon();
            ApplyTheme();
            WireDirtyTracking();
            RefreshProfileList(null);
            RestoreLastProfile();
            RefreshFtpExplorerConnectState();
            Log("Store: " + _store.DatabasePath);
            LogPreferencesStartup();
            Log("Seleziona o apri una soluzione (.sln). Usa «Salva Profilo» / «Salva come» (dati in NetPublisher.db).");
            var importLog = NetPublisherDb.Instance.GetMeta("LegacyImportLog");
            if (!string.IsNullOrWhiteSpace(importLog))
                Log("Migrazione legacy completata verso NetPublisher.db.");
            _progress.ResetIdle("Pronto");
            SetStatusReady(_current != null ? "Profilo pronto" : "Pronto");
            ApplyProfileComboLock();
            AvvioServiziBackground.QuandoCheckUpdateCompletato(Dispatcher, RefreshUpdateHeaderButton);
            RefreshUpdateHeaderButton();
            RefreshLicenseHeaderButton();
            var workstationReason = LicenseHost.OfferWorkstationAuthIfPending(this);
            if (!string.IsNullOrWhiteSpace(workstationReason))
                ShowLicenseStatusWindow(workstationReason);
            if (ProfileQuotaGuard.HasExcessProfiles(_store))
                MessageBox.Show(this, ProfileQuotaGuard.ExcessProfilesMessage, "Licenza",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void LogPreferencesStartup()
        {
            Log("Preferenze: " + _preferences.FilePath);
            if (!_preferences.HasPreferences)
                Log("Preferenze: nessuna riga in DB (verranno create al primo salvataggio).");
        }

        /// <summary>Apre la gestione licenza condivisa e aggiorna il pulsante al ritorno.</summary>
        private void btnHeaderLicense_Click(object sender, RoutedEventArgs e)
        {
            ShowLicenseStatusWindow(null);
        }

        /// <summary>Apre lo stato licenza (unico punto UI per vedere/importare/attivare la postazione).</summary>
        private void ShowLicenseStatusWindow(string reason)
        {
            var dlg = new SoftStoreWPFHelper.SoftStoreLicenseStatusWindow(
                LicenseHost.GetStatus,
                LicenseHost.ImportKeyFile,
                (owner, activateReason) => LicenseHost.MostraAttivazione(owner, activateReason),
                reason) { Owner = this };
            dlg.ShowDialog();
            RefreshLicenseHeaderButton();
        }

        private void btnHeaderAuthenticateGitHub_Click(object sender, RoutedEventArgs e)
        {
            ShowConnectionsWindow(ConnectionsWindowTabs.Git);
        }

        private void btnGitAuthenticate_Click(object sender, RoutedEventArgs e)
        {
            ShowConnectionsWindow(ConnectionsWindowTabs.Git);
        }

        private void btnHeaderHelp_Click(object sender, RoutedEventArgs e) => AppHelpHtml.Open(this);

        /// <summary>Opzione interna: avvia il comando di LocalStore.json sul profilo corrente.</summary>
        private void btnPublishOnline_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null || string.IsNullOrWhiteSpace(_current.SolutionName))
            {
                MessageBox.Show(this, "Seleziona un profilo soluzione prima di pubblicare OnLine.",
                    "Pubblica OnLine", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var config = LocalStoreConfig.TryLoad();
            if (config == null)
            {
                MessageBox.Show(this, "LocalStore.json assente o non valido.",
                    "Pubblica OnLine", MessageBoxButton.OK, MessageBoxImage.Information);
                ApplyLocalStoreVisibility();
                return;
            }

            var values = new SolutionProfileValues
            {
                ProfileId = (_current.ProfileId ?? "").Trim(),
                SolutionName = (_current.SolutionName ?? "").Trim(),
                SolutionPath = (_current.SolutionPath ?? "").Trim(),
                ProductCode = NormalizeLocalStoreCode(_current.SolutionName)
            };
            var dbPath = NetPublisherDb.Instance.DatabasePath;
            if (!config.TryBuildLaunch(values, dbPath, out var executable, out var arguments, out var error))
            {
                MessageBox.Show(this, error ?? "Comando LocalStore non valido.",
                    "Pubblica OnLine", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo(executable)
                {
                    WorkingDirectory = Path.GetDirectoryName(executable) ?? ProfileStore.GetExecutableDirectory(),
                    UseShellExecute = false,
                    Arguments = arguments ?? ""
                });
            }
            catch (Exception ex) when (ex is IOException || ex is Win32Exception || ex is UnauthorizedAccessException)
            {
                MessageBox.Show(this, ex.Message, "Pubblica OnLine", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private static string NormalizeLocalStoreCode(string solutionName)
        {
            var name = (solutionName ?? "").Trim().ToUpperInvariant();
            if (name.Length == 0)
                return "";
            var chars = new List<char>();
            foreach (var c in name)
            {
                if (char.IsLetterOrDigit(c) || c == '-' || c == '_')
                    chars.Add(c);
            }
            return new string(chars.ToArray());
        }

        /// <summary>Mostra «Pubblica OnLine» solo se esiste LocalStore.json (opzione non commerciale).</summary>
        private void ApplyLocalStoreVisibility()
        {
            var visible = LocalStoreConfig.Exists() && LocalStoreConfig.TryLoad() != null;
            btnPublishToSite.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        private void btnHeaderPreferences_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new PreferencesWindow(_preferences) { Owner = this };
            if (dlg.ShowDialog() != true) return;
            Log("Preferenze salvate: " + _preferences.FilePath);
            SetStatusReady("Preferenze salvate");
        }

        private void btnHeaderCommands_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new CommandsWindow(_preferences) { Owner = this };
            if (dlg.ShowDialog() != true) return;
            Log("Comandi salvati: " + _preferences.FilePath);
            SetStatusReady("Comandi salvati");
        }

        private void btnHeaderConnections_Click(object sender, RoutedEventArgs e)
        {
            ShowConnectionsWindow(ConnectionsWindowTabs.Ftp);
        }

        /// <summary>
        /// Forza l'avvio dell'aggiornamento (nessun prompt: il click è la conferma).
        /// Se CheckUpdate.exe parte, NetPublisher esce subito: CU aggiorna e riapre l'app.
        /// </summary>
        private void btnHeaderUpdate_Click(object sender, RoutedEventArgs e)
        {
            if (_progress != null && _progress.IsBusy)
            {
                MessageBox.Show(this, "Attendi la fine dell'operazione in corso.", "Aggiornamento",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!CheckUpdateClient.ForzaAggiornamento(Assembly.GetExecutingAssembly(), this, App.CodiceProdotto))
                return;
            Log("Aggiornamento avviato da header: chiusura per aggiornamento.");
            Application.Current?.Shutdown();
        }

        private void ReloadGitConnectionCombo()
        {
            if (cmbGitConnection == null || _gitConnections == null) return;
            var selected = GetSelectedGitConnectionId();
            cmbGitConnection.Items.Clear();
            cmbGitConnection.Items.Add(new ConnectionListItem(null, "(nessuna)"));
            foreach (var c in _gitConnections.List())
            {
                var label = !string.IsNullOrWhiteSpace(c.Name)
                    ? c.Name.Trim()
                    : (c.Username ?? "").Trim();
                if (string.IsNullOrWhiteSpace(label)) label = c.Id;
                cmbGitConnection.Items.Add(new ConnectionListItem(c.Id, label));
            }
            SelectGitConnection(selected);
            _ = ReloadGitHubRemoteComboAsync();
        }

        private string GetSelectedGitConnectionId()
        {
            var item = cmbGitConnection != null ? cmbGitConnection.SelectedItem as ConnectionListItem : null;
            return item != null ? item.Id : null;
        }

        private string ResolveGitHubTokenForUi()
        {
            var id = GetSelectedGitConnectionId();
            if (!string.IsNullOrWhiteSpace(id) && _gitConnections != null)
            {
                var t = _gitConnections.ResolvePersonalAccessToken(id);
                if (!string.IsNullOrWhiteSpace(t)) return t.Trim();
            }
            var prefs = PreferencesStore.Instance?.Current;
            return prefs != null ? (prefs.GitPersonalAccessToken ?? "").Trim() : "";
        }

        private async System.Threading.Tasks.Task ReloadGitHubRemoteComboAsync()
        {
            if (cmbGitHubRemote == null || _gitHubRemoteComboBusy) return;
            _gitHubRemoteComboBusy = true;
            _gitHubRemoteComboSuppress = true;
            try
            {
                var currentUrl = (txtGitRemoteUrl?.Text ?? "").Trim();
                cmbGitHubRemote.Items.Clear();
                cmbGitHubRemote.Items.Add(new GitHubRemoteItem("(manuale / altro…)", "", ""));
                var token = ResolveGitHubTokenForUi();
                if (string.IsNullOrWhiteSpace(token))
                {
                    cmbGitHubRemote.SelectedIndex = 0;
                    cmbGitHubRemote.ToolTip =
                        "Imposta un Personal Access Token in Connessioni → Git per elencare i repository.";
                    return;
                }

                cmbGitHubRemote.ToolTip =
                    "Repository GitHub dell'account (PAT Connessione). Seleziona per impostare URL remoto.";
                try
                {
                    var list = await _gitHubRepos.ListReposAsync(token, System.Threading.CancellationToken.None)
                        .ConfigureAwait(true);
                    foreach (var r in list)
                    {
                        if (r == null || string.IsNullOrWhiteSpace(r.CloneUrl)) continue;
                        var label = string.IsNullOrWhiteSpace(r.FullName) ? r.Name : r.FullName;
                        cmbGitHubRemote.Items.Add(new GitHubRemoteItem(
                            label, (r.CloneUrl ?? "").Trim(), (r.DefaultBranch ?? "main").Trim()));
                    }
                }
                catch (Exception ex)
                {
                    Log("Repo GitHub: elenco non disponibile (" + ex.Message + ").");
                }

                SelectGitHubRemoteByUrl(currentUrl);
            }
            finally
            {
                _gitHubRemoteComboSuppress = false;
                _gitHubRemoteComboBusy = false;
            }
        }

        private void SelectGitHubRemoteByUrl(string cloneUrl)
        {
            if (cmbGitHubRemote == null) return;
            _gitHubRemoteComboSuppress = true;
            try
            {
                var url = (cloneUrl ?? "").Trim();
                if (!string.IsNullOrWhiteSpace(url))
                {
                    for (var i = 0; i < cmbGitHubRemote.Items.Count; i++)
                    {
                        var item = cmbGitHubRemote.Items[i] as GitHubRemoteItem;
                        if (item == null || string.IsNullOrWhiteSpace(item.CloneUrl)) continue;
                        if (string.Equals(item.CloneUrl, url, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(item.CloneUrl.TrimEnd('/'), url.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)
                            || string.Equals(NormalizeGitHubCloneUrl(item.CloneUrl), NormalizeGitHubCloneUrl(url),
                                StringComparison.OrdinalIgnoreCase))
                        {
                            cmbGitHubRemote.SelectedIndex = i;
                            return;
                        }
                    }
                }
                if (cmbGitHubRemote.Items.Count > 0)
                    cmbGitHubRemote.SelectedIndex = 0;
            }
            finally
            {
                _gitHubRemoteComboSuppress = false;
            }
        }

        private static string NormalizeGitHubCloneUrl(string url)
        {
            var t = (url ?? "").Trim();
            if (t.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                t = t.Substring(0, t.Length - 4);
            return t.TrimEnd('/');
        }

        private void cmbGitHubRemote_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_gitHubRemoteComboSuppress || IsLoadingUi) return;
            var item = cmbGitHubRemote?.SelectedItem as GitHubRemoteItem;
            if (item == null || string.IsNullOrWhiteSpace(item.CloneUrl)) return;
            BeginLoadingUi();
            try
            {
                txtGitRemoteUrl.Text = item.CloneUrl;
                if (!string.IsNullOrWhiteSpace(item.DefaultBranch)
                    && (string.IsNullOrWhiteSpace(txtGitBranch.Text)
                        || string.Equals(txtGitBranch.Text.Trim(), "main", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(txtGitBranch.Text.Trim(), "master", StringComparison.OrdinalIgnoreCase)))
                    txtGitBranch.Text = item.DefaultBranch;
            }
            finally
            {
                EndLoadingUi();
            }
            NotifyUserProfileDirty();
        }

        private sealed class GitHubRemoteItem
        {
            public string Label { get; }
            public string CloneUrl { get; }
            public string DefaultBranch { get; }

            public GitHubRemoteItem(string label, string cloneUrl, string defaultBranch)
            {
                Label = label ?? "";
                CloneUrl = cloneUrl ?? "";
                DefaultBranch = defaultBranch ?? "";
            }
        }

        private void SelectGitConnection(string connectionId)
        {
            if (cmbGitConnection == null) return;
            if (string.IsNullOrWhiteSpace(connectionId))
            {
                if (cmbGitConnection.Items.Count > 0) cmbGitConnection.SelectedIndex = 0;
                return;
            }
            for (var i = 0; i < cmbGitConnection.Items.Count; i++)
            {
                var item = cmbGitConnection.Items[i] as ConnectionListItem;
                if (item != null && string.Equals(item.Id, connectionId, StringComparison.OrdinalIgnoreCase))
                {
                    cmbGitConnection.SelectedIndex = i;
                    return;
                }
            }
            if (cmbGitConnection.Items.Count > 0) cmbGitConnection.SelectedIndex = 0;
        }

        public void ShowConnectionsWindow(string initialTab)
        {
            var dlg = new ConnectionsWindow(_connections, _gitConnections)
            {
                Owner = this,
                InitialTab = initialTab ?? ConnectionsWindowTabs.Ftp
            };
            dlg.ShowDialog();
            if (!dlg.DataChanged) return;
            RefreshFtpExplorerConnectState();
            _ftpTabs.ReloadAllConnections();
            ReloadGitConnectionCombo();
        }

        private void menuPreferences_Click(object sender, RoutedEventArgs e)
        {
            btnHeaderPreferences_Click(sender, e);
        }

        private void menuCommands_Click(object sender, RoutedEventArgs e)
        {
            btnHeaderCommands_Click(sender, e);
        }

        private void MainWindow_ContentRendered(object sender, EventArgs e)
        {
            if (_mainSplitRestored) return;
            _mainSplitRestored = true;
            //RestoreMainSplit();
        }

        private void RestoreLastProfile()
        {
            var state = _preferences.Current;
            try
            {
                if (!string.IsNullOrWhiteSpace(state.LastSolutionName))
                {
                    var match = _store.ListProfiles().FirstOrDefault(p =>
                        string.Equals(p.SolutionName, state.LastSolutionName, StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                    {
                        LoadProfile(match, "Ripristinato ultimo profilo: " + match.SolutionName);
                        return;
                    }
                }
                if (!string.IsNullOrWhiteSpace(state.LastSolutionPath) && File.Exists(state.LastSolutionPath))
                {
                    SelectSolution(state.LastSolutionPath);
                    Log("Ripristinato ultimo profilo da path .sln: " + state.LastSolutionPath);
                    return;
                }
            }
            catch (Exception ex)
            {
                Log("Impossibile ripristinare ultimo profilo: " + ex.Message);
            }
        }

        private void RememberLastProfile()
        {
            if (_current == null) return;
            try
            {
                _preferences.SaveLastSolution(_current.SolutionName, _current.SolutionPath);
            }
            catch (Exception ex)
            {
                Log("Avviso: stato ultimo profilo non salvato: " + ex.Message);
            }
        }

        //private void RestoreMainSplit()
        //{
        //    try
        //    {
        //        var state = _preferences.Current;
        //        if (state.MainSplitLogWidth <= 0 || colLog == null || colRight == null || splitMain == null)
        //            return;
        //        if (splitMain.ActualWidth <= 0)
        //            return;
        //        var width = state.MainSplitLogWidth;
        //        var max = splitMain.ActualWidth - colRight.MinWidth - 20;
        //        if (max > colLog.MinWidth)
        //            width = Math.Min(width, max);
        //        width = Math.Max(width, colLog.MinWidth);
        //        colLog.Width = new GridLength(width);
        //        colRight.Width = new GridLength(1, GridUnitType.Star);
        //    }
        //    catch { /* restore best-effort */ }
        //}

        //private double ReadMainSplitLogWidth()
        //{
        //    if (colLog == null) return 0;
        //    var width = colLog.ActualWidth;
        //    if (width <= 0 && colLog.Width.IsAbsolute)
        //        width = colLog.Width.Value;
        //    return width;
        //}

        //private void PersistMainSplit()
        //{
        //    try
        //    {
        //        var width = ReadMainSplitLogWidth();
        //        if (width > 0)
        //            _preferences.SaveMainSplitLogWidth(width);
        //    }
        //    catch { /* persist best-effort */ }
        //}

        //private void PersistSessionState()
        //{
        //    try
        //    {
        //        var width = ReadMainSplitLogWidth();
        //        if (_current != null)
        //            _preferences.SaveSession(_current.SolutionName, _current.SolutionPath, width);
        //        else if (width > 0)
        //            _preferences.SaveMainSplitLogWidth(width);
        //    }
        //    catch { /* persist best-effort */ }
        //}

        private void chkShowTab_Changed(object sender, RoutedEventArgs e)
        {
            if (IsLoadingUi) return;
            ApplyTabVisibilityFromUi();
            NotifyUserProfileDirty();
        }

        private void ApplyTabVisibilityFromUi()
        {
            ApplyTabVisibility();
            //EnsureVisibleTabSelected(tabsLeft, tabLog, tabEsploraFtp);
            EnsureVisibleTabSelected(tabs, tabCopia, tabFtp, tabFtpZip, tabGit, tabLog);
        }

        /// <summary>
        /// Applica la visibilità dei tab e posiziona la selezione sul primo TabItem disponibile (visibile).
        /// Usata quando si cambia/seleziona un profilo: si deve atterrare sul primo tab visibile.
        /// </summary>
        private void ApplyTabVisibilityAndSelectFirstVisibleTab()
        {
            ApplyTabVisibility();
            SelectFirstVisibleTab(tabs);
        }

        /// <summary>Applica solo la visibilità dei tab in base alle preferenze del profilo (senza toccare la selezione).</summary>
        private void ApplyTabVisibility()
        {
            var showCopia = chkShowTabCopia == null || chkShowTabCopia.IsChecked == true;
            var showCompleto = chkShowTabCompleto == null || chkShowTabCompleto.IsChecked == true;
            var showCompresso = chkShowTabCompresso == null || chkShowTabCompresso.IsChecked == true;
            var showGit = chkShowTabGit == null || chkShowTabGit.IsChecked == true;
            SetTabItemVisibility(tabLog, true);
            SetTabItemVisibility(tabCopia, showCopia);
            SetTabItemVisibility(tabFtp, showCompleto);
            SetTabItemVisibility(tabFtpZip, showCompresso);
            SetTabItemVisibility(tabGit, showGit);
        }

        /// <summary>Seleziona il primo TabItem visibile rispettando l'ordine dei tab nel TabControl.</summary>
        private static void SelectFirstVisibleTab(TabControl control)
        {
            if (control == null) return;
            foreach (var item in control.Items)
            {
                if (item is TabItem tab && tab.Visibility == Visibility.Visible)
                {
                    control.SelectedItem = tab;
                    return;
                }
            }
        }

        private static void SetTabItemVisibility(TabItem tab, bool visible)
        {
            if (tab == null) return;
            tab.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        private static void EnsureVisibleTabSelected(TabControl control, params TabItem[] tabs)
        {
            if (control == null || tabs == null || tabs.Length == 0) return;
            var current = control.SelectedItem as TabItem;
            if (current != null && current.Visibility == Visibility.Visible)
                return;
            foreach (var tab in tabs)
            {
                if (tab == null || tab.Visibility != Visibility.Visible) continue;
                control.SelectedItem = tab;
                return;
            }
        }

        /// <summary>Porta in primo piano il tab «Log operazioni» quando parte la pubblicazione online.</summary>
        private void MostraTabLogOperazioni()
        {
            if (tabs == null || tabLog == null) return;
            if (_current == null || _operations.WorkflowRunning) return;
            tabs.SelectedItem = tabLog;
        }

        /// <summary>Sì=salva, No=scarta, Annulla=resta. true = si può proseguire.</summary>
        private bool ConfirmLeaveDirtyProfile()
        {
            if (_current == null || !_profileUi.IsProfileDirty) return true;
            var name = string.IsNullOrWhiteSpace(_current.SolutionName) ? "corrente" : _current.SolutionName;
            var result = MessageBox.Show(this,
                "Il profilo «" + name + "» ha modifiche non salvate.\n\nVuoi salvarle prima di continuare?",
                "Profilo modificato",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Warning,
                MessageBoxResult.Yes);
            if (result == MessageBoxResult.Cancel) return false;
            if (result == MessageBoxResult.Yes) return SaveCurrent();
            HideProfileSaveBadge();
            return true;
        }

        //private void splitMain_DragCompleted(object sender, DragCompletedEventArgs e)
        //{
        //    PersistMainSplit();
        //}

        //private void splitMain_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        //{
        //    PersistMainSplit();
        //}

        private void ApplyAppIcon()
        {
            if (AppIconHelper.TryApplyPack(this))
                return;
            var asm = typeof(MainWindow).Assembly;
            var embedded = asm.GetManifestResourceNames();
            string resourceName = null;
            if (embedded != null)
            {
                foreach (var name in embedded)
                {
                    if (name != null && name.EndsWith("Resources.app.ico", StringComparison.OrdinalIgnoreCase))
                    {
                        resourceName = name;
                        break;
                    }
                }
            }
            if (!string.IsNullOrWhiteSpace(resourceName) && AppIconHelper.TryApplyEmbedded(this, asm, resourceName))
                return;
            var candidates = new[]
            {
                Path.Combine(ProfileStore.GetExecutableDirectory(), "Resources", "app.ico"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources", "app.ico"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\Resources\app.ico"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\..\Resources\app.ico")
            };
            AppIconHelper.TryApply(this, candidates);
        }

        private void SetupFtpTabs()
        {
            _ftpTabs.CreateIfNeeded(BuildFtpFullDesignerRefs(), BuildFtpZipDesignerRefs());
            _ftpTabs.Initialize(
                _connections,
                () => NotifyUserProfileDirty(),
                RefreshFtpExplorerConnectState,
                RefreshFtpExplorerConnectState,
                () => IsLoadingUi);
        }

        private FtpTabDesignerRefs BuildFtpFullDesignerRefs()
        {
            return new FtpTabDesignerRefs
            {
                Tab = tabFtp,
                Connection = cmbFtpConnection,
                RefreshConnection = btnFtpRefreshConnection,
                RemotePath = cmbFtpRemote,
                BrowseRemote = btnBrowseFtpRemote,
                Exclude = txtFtpExclude,
                Transfer = btnFtpTransfer
            };
        }

        private FtpTabDesignerRefs BuildFtpZipDesignerRefs()
        {
            return new FtpTabDesignerRefs
            {
                Tab = tabFtpZip,
                Connection = cmbFtpZipConnection,
                RefreshConnection = btnFtpZipRefreshConnection,
                RemotePath = cmbFtpZipRemote,
                BrowseRemote = btnBrowseFtpZipRemote,
                ZipFileName = txtZipFileName,
                Exclude = txtFtpZipExclude,
                Transfer = btnFtpZipTransfer
            };
        }

        private void ApplyTheme()
        {
            AppTheme.ApplyBrowseButton(btnOpenPublishPath);
            AppTheme.ApplyBrowseButton(btnBrowseSolutionPath);
            AppTheme.ApplyBrowseButton(btnBrowsePublishProject);
            AppTheme.ApplyBrowseButton(btnCopyBrowse);
            _ftpTabs.RestyleIconButtons();
            StyleFtpOpenInExplorerButton(btnFtpOpenInExplorer);
            StyleFtpOpenInExplorerButton(btnFtpZipOpenInExplorer);
            ApplyHeaderChromeButtons();
            ApplyGlyphButtons();
        }

        private void ApplyHeaderChromeButtons()
        {
            RefreshUpdateHeaderButton();
            RefreshLicenseHeaderButton();
        }

        /// <summary>
        /// Pulsante header «Aggiornamenti disponibili»: compare se la verifica silenziosa
        /// all'avvio ha trovato un aggiornamento (CheckUpdateClient.AggiornamentoDisponibile).
        /// </summary>
        private void RefreshUpdateHeaderButton()
        {
            if (btnHeaderUpdate == null) return;
            var disponibile = CheckUpdateClient.AggiornamentoDisponibile;
            btnHeaderUpdate.Visibility = disponibile ? Visibility.Visible : Visibility.Collapsed;
            if (!disponibile) return;
            GlyphButtonHelper.Set(btnHeaderUpdate, "\uE777", "Aggiornamenti disponibili");
            btnHeaderUpdate.ToolTip = "Aggiornamento disponibile: avvia subito CheckUpdate (l'app si chiude, si aggiorna e si riapre).";
        }

        private void RefreshLicenseHeaderButton()
        {
            if (btnHeaderLicense == null) return;
            var status = LicenseHost.GetStatus();
            btnHeaderLicense.Content = status.HeaderLabel;
            btnHeaderLicense.ToolTip = string.IsNullOrWhiteSpace(status.Message)
                ? (status.Licensed
                    ? "Licenza SoftStore attiva su questa postazione"
                    : "Apri per attivare o importare la licenza SoftStore")
                : status.Message;
            ApplyProfileComboLock();
        }

        private void ApplyGlyphButtons()
        {
            GlyphButtonHelper.Set(btnOpenSolution, "\uE8E5", "Apri .sln");
            GlyphButtonHelper.Set(btnReload, "\uE72C", "Ricarica");
            GlyphButtonHelper.Set(btnOpenInVisualStudio, "\uE8A5", "Apri in VS");
            GlyphButtonHelper.Set(btnSave, "\uE74E", "Salva");
            GlyphButtonHelper.Set(btnSaveAs, "\uE8C8", "Salva come…");
            GlyphButtonHelper.Set(btnPublishToSite, "\uE8A1", "Pubblica OnLine");
            ApplyLocalStoreVisibility();
            GlyphButtonHelper.Set(btnDeleteProfile, "\uE74D", "Elimina profilo");
            GlyphButtonHelper.Set(btnOpenStatusline, "\uE8B7", "Apri cartella soluzione");
            GlyphButtonHelper.Set(btnPublishProject, "\uE898", "Pubblica");
            GlyphButtonHelper.Set(btnRunWorkflow, "\uE768", "Distribuisci");
            GlyphButtonHelper.Set(btnManageReadme, "\uE8A5", "Gestisci README");
            GlyphButtonHelper.Set(btnClearSnapshot, "\uE894", "Pulisci snapshot");
            GlyphButtonHelper.Set(btnClearLog, "\uE74D", "Pulisci log");
            _ftpTabs.ApplyTransferGlyphs();
            GlyphButtonHelper.Set(btnGitInit, "\uE8B7", "Init");
            GlyphButtonHelper.Set(btnGitRemove, "\uE74D", "Rimuovi Git");
            GlyphButtonHelper.Set(btnGitRemote, "\uE968", "Configura remote");
            GlyphButtonHelper.Set(btnGitRepos, "\uE8F1", "Repository GitHub");
            GlyphButtonHelper.Set(btnGitUpdate, "\uE72C", "Aggiorna");
            GlyphButtonHelper.Set(btnGitStatus, "\uE8FD", "Stato");
            GlyphButtonHelper.Set(btnGitDistribute, "\uE753", "Distribuisci…");
            GlyphButtonHelper.Set(btnCopyAdd, "\uE710", "Aggiungi");
            GlyphButtonHelper.Set(btnCopyRemove, "\uE74D", "Rimuovi");
            GlyphButtonHelper.Set(btnDistributeCopy, "\uE8C8", "Distribuisci Copia");
            GlyphButtonHelper.Set(btnFtpOrphans, "\uE894", "Verifica Oggetti Orfani");
            GlyphButtonHelper.Set(btnFtpZipOrphans, "\uE894", "Verifica Oggetti Orfani");
            GlyphButtonHelper.Set(btnGitOrphans, "\uE894", "Verifica Oggetti Orfani");
        }

        private void RefreshFtpExplorerConnectState()
        {
            _ftpExplorerWindow?.ReloadConnections();
        }

        private void tabsLeft_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
        }

        private void tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e == null || e.Source != tabs) return;
        }

        private void WireDirtyTracking()
        {
            RoutedEventHandler onClick = (s, e) => NotifyUserProfileDirty();
            TextChangedEventHandler onText = (s, e) =>
            {
                if (!CanNotifyProfileDirty) return;
                var el = s as FrameworkElement;
                if (el != null && !el.IsKeyboardFocusWithin) return;
                NotifyUserProfileDirty();
            };
            SelectionChangedEventHandler onSelection = (s, e) =>
            {
                if (!CanNotifyProfileDirty) return;
                var el = s as FrameworkElement;
                if (el != null && !el.IsKeyboardFocusWithin) return;
                NotifyUserProfileDirty();
            };
            txtGitRepo.TextChanged += onText;
            txtGitRemoteUrl.TextChanged += onText;
            txtGitRemote.TextChanged += onText;
            txtGitBranch.TextChanged += onText;
            chkGitSources.Click += onClick;
            chkGitRelease.Click += onClick;
            chkGitCommit.Click += onClick;
            if (gridCopyTargets != null)
                gridCopyTargets.CellEditEnding += (s, ev) => NotifyUserProfileDirty();
            chkGitPush.Click += onClick;
            chkGitTag.Click += onClick;
            txtGitCommitMsg.TextChanged += onText;
            txtGitTagPrefix.TextChanged += onText;
            cmbGitConnection.SelectionChanged += onSelection;
            cmbGitConnection.SelectionChanged += (s, e) =>
            {
                if (IsLoadingUi || _gitHubRemoteComboBusy) return;
                _ = ReloadGitHubRemoteComboAsync();
            };
            if (cmbGitHubRemote != null)
                cmbGitHubRemote.SelectionChanged += cmbGitHubRemote_SelectionChanged;
            if (txtGitRemoteUrl != null)
            {
                txtGitRemoteUrl.LostFocus += (s, e) =>
                {
                    if (IsLoadingUi || _gitHubRemoteComboSuppress) return;
                    SelectGitHubRemoteByUrl(txtGitRemoteUrl.Text);
                };
            }
            cmbPublishProject.SelectionChanged += onSelection;
            cmbPublishProfile.SelectionChanged += onSelection;
            txtPublishPath.TextChanged += onText;
        }

        private bool CanNotifyProfileDirty => _profileUi.CanNotifyProfileDirty;

        private void NotifyUserProfileDirty()
        {
            _profileUi.NotifyUserProfileDirty();
        }

        private bool IsLoadingUi => _profileUi.IsLoadingUi;

        private void BeginLoadingUi()
        {
            _profileUi.BeginLoadingUi();
        }

        private void EndLoadingUi()
        {
            _profileUi.EndLoadingUi();
        }

        private void SetProfileSaveBadgeModified()
        {
            _profileUi.SetProfileSaveBadgeModified();
        }

        private void SetProfileSaveBadgeSaved()
        {
            _profileUi.SetProfileSaveBadgeSaved();
        }

        private void HideProfileSaveBadge()
        {
            _profileUi.HideProfileSaveBadge();
        }

        private void btnOpenSolution_Click(object sender, RoutedEventArgs e)
        {
            BrowseAndSelectSolution();
        }

        private void btnBrowseSolutionPath_Click(object sender, RoutedEventArgs e)
        {
            BrowseAndSelectSolution();
        }

        private void BrowseAndSelectSolution()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Solution files (*.sln;*.slnx)|*.sln;*.slnx|All files (*.*)|*.*",
                Title = "Seleziona soluzione"
            };
            var current = _current != null ? (_current.SolutionPath ?? "").Trim() : "";
            if (!string.IsNullOrWhiteSpace(current))
            {
                try
                {
                    dlg.InitialDirectory = Path.GetDirectoryName(current) ?? "";
                    dlg.FileName = Path.GetFileName(current);
                }
                catch { /* ignore */ }
            }
            if (dlg.ShowDialog(this) != true) return;
            SelectSolution(dlg.FileName);
        }

        private void txtSolutionPath_LostFocus(object sender, RoutedEventArgs e)
        {
            TryApplySolutionPathFromTextBox();
        }

        private void txtSolutionPath_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            TryApplySolutionPathFromTextBox();
        }

        private void TryApplySolutionPathFromTextBox()
        {
            if (IsLoadingUi || txtSolutionPath == null) return;
            var typed = (txtSolutionPath.Text ?? "").Trim();
            var current = _current != null ? (_current.SolutionPath ?? "").Trim() : "";
            if (string.Equals(typed, current, StringComparison.OrdinalIgnoreCase))
                return;
            if (string.IsNullOrWhiteSpace(typed))
            {
                txtSolutionPath.Text = current;
                return;
            }
            if (!File.Exists(typed))
            {
                MessageBox.Show(this, "File soluzione non trovato:\n" + typed,
                    "Path", MessageBoxButton.OK, MessageBoxImage.Warning);
                txtSolutionPath.Text = current;
                return;
            }
            SelectSolution(typed);
        }

        private void btnReload_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null || string.IsNullOrWhiteSpace(_current.SolutionName))
            {
                RefreshProfileList(null);
                return;
            }
            if (_profileUi.IsProfileDirty && !ConfirmLeaveDirtyProfile())
                return;
            try
            {
                var name = _current.SolutionName.Trim();
                if (!_store.Exists(name))
                {
                    MessageBox.Show(this, "Profilo non trovato nel database:\n" + name, "Ricarica", MessageBoxButton.OK, MessageBoxImage.Warning);
                    RefreshProfileList(null);
                    return;
                }
                var profile = _store.LoadByName(name);
                HideProfileSaveBadge();
                LoadProfile(profile, "Profilo ricaricato: " + _store.GetProfilePath(name));
            }
            catch (Exception ex)
            {
                LogError("ERRORE ricarica: " + ex.Message);
                MessageBox.Show(this, ex.Message, "Ricarica", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void btnOpenInVisualStudio_Click(object sender, RoutedEventArgs e)
        {
            var path = _current != null ? (_current.SolutionPath ?? "").Trim() : "";
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                MessageBox.Show(this, "Nessuna soluzione selezionata o file .sln/.slnx non trovato.",
                    "Apri in VS", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                LogError("Apertura in Visual Studio: " + ex.Message);
                MessageBox.Show(this, ex.Message, "Apri in VS", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void cmbSolutions_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoadingUi) return;
            var name = cmbSolutions.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(name)) return;
            if (_current != null &&
                string.Equals(_current.SolutionName, name, StringComparison.OrdinalIgnoreCase))
                return;
            if (WarnAndBlockProfileChange(name))
            {
                RestoreComboSelection(_current != null ? _current.SolutionName : "");
                return;
            }
            var profiles = _store.ListProfiles();
            var match = profiles.FirstOrDefault(p =>
                string.Equals(p.SolutionName, name, StringComparison.OrdinalIgnoreCase));
            if (match == null) return;
            LoadProfile(match, "Profilo caricato: " + name);
        }

        private void RestoreComboSelection(string solutionName)
        {
            BeginLoadingUi();
            try
            {
                if (string.IsNullOrWhiteSpace(solutionName))
                    cmbSolutions.SelectedIndex = -1;
                else
                {
                    var idx = cmbSolutions.Items.IndexOf(solutionName);
                    if (idx >= 0) cmbSolutions.SelectedIndex = idx;
                }
            }
            finally
            {
                EndLoadingUi();
            }
        }

        private void ApplyProfileComboLock()
        {
            if (cmbSolutions == null) return;
            var locked = ProfileQuotaGuard.HasExcessProfiles(_store);
            cmbSolutions.IsEnabled = !locked;
            cmbSolutions.ToolTip = locked ? ProfileQuotaGuard.ExcessProfilesMessage : null;
        }

        private bool WarnAndBlockProfileChange(string incomingName)
        {
            if (!ProfileQuotaGuard.HasExcessProfiles(_store)) return false;
            if (_current == null) return false;
            var currentName = (_current.SolutionName ?? "").Trim();
            if (string.Equals(currentName, (incomingName ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
                return false;
            MessageBox.Show(this, ProfileQuotaGuard.ExcessProfilesMessage, "Licenza",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return true;
        }

        private void SelectSolution(string solutionPath)
        {
            try
            {
                if (WarnAndBlockProfileChange(SolutionScanner.GetSolutionName(solutionPath)))
                    return;
                var profile = _store.LoadOrCreate(solutionPath);
                LoadProfile(profile, "Profilo collegato: " + _store.GetProfilePath(profile.SolutionName));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Errore", MessageBoxButton.OK, MessageBoxImage.Error);
                LogError("ERRORE: " + ex.Message);
            }
        }

        private void LoadProfile(SolutionProfile profile, string logMessage)
        {
            if (profile == null) return;
            var previousName = _current != null ? (_current.SolutionName ?? "") : "";
            var incomingName = profile.SolutionName ?? "";
            var profileChanged = !string.Equals(previousName, incomingName, StringComparison.OrdinalIgnoreCase);
            if (_current != null && _profileUi.IsProfileDirty && !ConfirmLeaveDirtyProfile())
            {
                RestoreComboSelection(previousName);
                return;
            }
            _profileUi.ProfileUiReady = false;
            _current = profile;
            BeginLoadingUi();
            try
            {
                if (profileChanged && txtLog != null)
                    txtLog.Document.Blocks.Clear();
                RefreshProfileList(profile.SolutionName);
                BindProfileToUi();
                RefreshBuildInfoFromSolution();
                EnsureProfileDirectories();
                RememberLastProfile();
            }
            finally
            {
                EndLoadingUi();
                HideProfileSaveBadge();
            }
            Log(logMessage);
            SetStatusReady("Profilo pronto");
            _profileUi.ProfileUiReady = true;
        }

        private void RefreshBuildInfoFromSolution()
        {
            if (_current == null || string.IsNullOrWhiteSpace(_current.SolutionPath) || !File.Exists(_current.SolutionPath))
            {
                if (cmbPublishProject != null)
                {
                    cmbPublishProject.Items.Clear();
                    cmbPublishProject.IsEnabled = false;
                }
                if (cmbPublishProfile != null)
                {
                    cmbPublishProfile.Items.Clear();
                    cmbPublishProfile.IsEnabled = false;
                }
                RefreshPublishPathFromSolution();
                return;
            }
            RefreshPublishProjectCombo();
            RefreshPublishProfileCombo();
            ApplyPublishSelectionsToProfile();
            RefreshPublishPathFromSolution();
        }

        private void RefreshPublishPathFromSolution()
        {
            if (txtPublishPath == null) return;
            if (_current == null)
            {
                SetPublishPathUi("", editable: true);
                RefreshPublishOutdatedBadge();
                return;
            }
            var fromVs = LocalPublishService.TryGetSolutionPublishDirectory(_current);
            if (!string.IsNullOrWhiteSpace(fromVs))
            {
                SetPublishPathUi(fromVs, editable: false);
                btnOpenPublishPath.ToolTip = "Apri cartella pubblicazione (da profilo .pubxml o path locale)";
                RefreshPublishOutdatedBadge();
                return;
            }
            var over = (_current.PublishDirectoryOverride ?? "").Trim();
            SetPublishPathUi(over, editable: true);
            btnOpenPublishPath.ToolTip = "Seleziona cartella di pubblicazione";
            RefreshPublishOutdatedBadge();
        }

        /// <summary>Mostra se la cartella Pubblicato è allineata all'ultimo invio.</summary>
        private void RefreshPublishOutdatedBadge()
        {
            if (pnlPublishOutdatedBadge == null || lblPublishOutdatedBadge == null) return;
            PublishStatus status;
            try { status = PublishFreshnessStore.GetStatus(_current); }
            catch { status = PublishStatus.None; }
            switch (status)
            {
                case PublishStatus.Outdated:
                    lblPublishOutdatedBadge.Text = "DA DISTRIBUIRE";
                    lblPublishOutdatedBadge.Foreground = AppTheme.LogLineTextOnErrorBrush;
                    pnlPublishOutdatedBadge.Background = AppTheme.ProfileModifiedBackgroundBrush;
                    pnlPublishOutdatedBadge.Visibility = Visibility.Visible;
                    break;
                case PublishStatus.Unknown:
                    lblPublishOutdatedBadge.Text = "NON CONFRONTABILE";
                    lblPublishOutdatedBadge.Foreground = AppTheme.LogLineTextOnLightBrush;
                    pnlPublishOutdatedBadge.Background = AppTheme.ProfileUnknownBackgroundBrush;
                    pnlPublishOutdatedBadge.Visibility = Visibility.Visible;
                    break;
                case PublishStatus.UpToDate:
                    lblPublishOutdatedBadge.Text = "AGGIORNATA";
                    lblPublishOutdatedBadge.Foreground = AppTheme.LogLineTextOnLightBrush;
                    pnlPublishOutdatedBadge.Background = AppTheme.ProfileUpdatedBackgroundBrush;
                    pnlPublishOutdatedBadge.Visibility = Visibility.Visible;
                    break;
                default:
                    pnlPublishOutdatedBadge.Visibility = Visibility.Collapsed;
                    break;
            }
        }

        private void SetPublishPathUi(string path, bool editable)
        {
            var value = path ?? "";
            // Forza il refresh WPF anche se il testo coincide visualmente col precedente profilo.
            if (string.Equals(txtPublishPath.Text, value, StringComparison.OrdinalIgnoreCase))
                txtPublishPath.Text = value + "\u200B";
            txtPublishPath.Text = value;
            txtPublishPath.IsReadOnly = !editable;
            if (btnOpenPublishPath != null)
                btnOpenPublishPath.IsEnabled = true;
        }

        private void RefreshPublishProjectCombo()
        {
            if (cmbPublishProject == null) return;
            BeginLoadingUi();
            try
            {
                cmbPublishProject.Items.Clear();
                if (_current == null || string.IsNullOrWhiteSpace(_current.SolutionPath) || !File.Exists(_current.SolutionPath))
                {
                    cmbPublishProject.IsEnabled = false;
                    return;
                }
                SolutionBuildInfo baseInfo;
                try { baseInfo = SolutionBuildDetector.Detect(_current.SolutionPath); }
                catch
                {
                    cmbPublishProject.IsEnabled = false;
                    return;
                }
                foreach (var proj in baseInfo.ProjectPaths.Where(File.Exists))
                {
                    cmbPublishProject.Items.Add(new ComboBoxItem
                    {
                        Content = Path.GetFileName(proj),
                        Tag = proj,
                        ToolTip = proj
                    });
                }
                if (cmbPublishProject.Items.Count == 0)
                {
                    cmbPublishProject.IsEnabled = false;
                    return;
                }
                cmbPublishProject.IsEnabled = true;
                var preferred = (_current.PublishProjectPath ?? "").Trim();
                if (string.IsNullOrWhiteSpace(preferred) || !File.Exists(preferred))
                    preferred = baseInfo.PrimaryProjectPath ?? "";
                SelectPublishProjectInCombo(preferred);
                // Se auto-detect non trova un match, seleziona il primo (sempre modificabile a mano).
                if (cmbPublishProject.SelectedItem == null)
                    cmbPublishProject.SelectedIndex = 0;
            }
            finally
            {
                EndLoadingUi();
            }
        }

        private void RefreshPublishProfileCombo()
        {
            if (cmbPublishProfile == null) return;
            BeginLoadingUi();
            try
            {
                cmbPublishProfile.Items.Clear();
                if (_current == null || string.IsNullOrWhiteSpace(_current.SolutionPath) || !File.Exists(_current.SolutionPath))
                {
                    cmbPublishProfile.IsEnabled = false;
                    cmbPublishProfile.ToolTip = "Profilo di pubblicazione Visual Studio (.pubxml)";
                    return;
                }
                var projectPath = GetPublishProjectPathForDetect();
                if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
                {
                    cmbPublishProfile.IsEnabled = false;
                    cmbPublishProfile.ToolTip = "Seleziona prima un progetto nella combo Progetto.";
                    return;
                }
                SolutionBuildInfo info;
                try
                {
                    info = SolutionBuildDetector.Detect(_current.SolutionPath, projectPath);
                }
                catch
                {
                    cmbPublishProfile.IsEnabled = false;
                    cmbPublishProfile.ToolTip = "Impossibile leggere i profili del progetto selezionato.";
                    return;
                }
                foreach (var pub in info.PublishProfiles)
                {
                    if (pub == null || string.IsNullOrWhiteSpace(pub.Name)) continue;
                    var tip = string.IsNullOrWhiteSpace(pub.FilePath) ? pub.Name : pub.FilePath;
                    if (!string.IsNullOrWhiteSpace(pub.PublishUrl))
                        tip = tip + Environment.NewLine + pub.PublishUrl;
                    cmbPublishProfile.Items.Add(new ComboBoxItem
                    {
                        Content = pub.Name,
                        Tag = pub.Name,
                        ToolTip = tip
                    });
                }
                if (cmbPublishProfile.Items.Count == 0)
                {
                    cmbPublishProfile.IsEnabled = false;
                    cmbPublishProfile.ToolTip =
                        "Nessun profilo .pubxml (C#: Properties\\PublishProfiles, VB.NET: My Project\\PublishProfiles). Pubblica non parte senza un profilo.";
                    return;
                }
                cmbPublishProfile.IsEnabled = true;
                cmbPublishProfile.ToolTip = "Profilo di pubblicazione Visual Studio (.pubxml) del progetto selezionato";
                var preferred = (_current.PublishProfileName ?? "").Trim();
                if (string.IsNullOrWhiteSpace(preferred) && info.ActivePublishProfile != null)
                    preferred = info.ActivePublishProfile.Name ?? "";
                SelectPublishProfileInCombo(preferred);
                if (cmbPublishProfile.SelectedItem == null)
                    cmbPublishProfile.SelectedIndex = 0;
            }
            finally
            {
                EndLoadingUi();
            }
        }

        private void SelectPublishProfileInCombo(string profileName)
        {
            if (string.IsNullOrWhiteSpace(profileName) || cmbPublishProfile == null) return;
            var wanted = profileName.Trim();
            foreach (var obj in cmbPublishProfile.Items)
            {
                if (!(obj is ComboBoxItem item)) continue;
                var tag = item.Tag as string;
                var content = item.Content as string;
                if (string.Equals(tag, wanted, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(content, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    cmbPublishProfile.SelectedItem = item;
                    return;
                }
            }
        }

        private void SelectPublishProjectInCombo(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath) || cmbPublishProject == null) return;
            string full;
            try { full = Path.GetFullPath(fullPath); }
            catch { return; }
            foreach (var obj in cmbPublishProject.Items)
            {
                if (!(obj is ComboBoxItem item)) continue;
                var tag = item.Tag as string;
                if (string.IsNullOrWhiteSpace(tag)) continue;
                try
                {
                    if (string.Equals(Path.GetFullPath(tag), full, StringComparison.OrdinalIgnoreCase))
                    {
                        cmbPublishProject.SelectedItem = item;
                        return;
                    }
                }
                catch { /* ignore */ }
            }
        }
         
        private string GetPublishProjectPathForDetect()
        {
            if (_current == null) return null;
            if (cmbPublishProject?.SelectedItem is ComboBoxItem item)
            {
                var path = item.Tag as string;
                if (!string.IsNullOrWhiteSpace(path)) return path;
            }
            var saved = (_current.PublishProjectPath ?? "").Trim();
            return string.IsNullOrWhiteSpace(saved) ? null : saved;
        }

        private string GetSelectedPublishProfileName()
        {
            if (cmbPublishProfile?.SelectedItem is ComboBoxItem item)
            {
                var name = item.Tag as string;
                if (!string.IsNullOrWhiteSpace(name)) return name.Trim();
                var content = item.Content as string;
                if (!string.IsNullOrWhiteSpace(content)) return content.Trim();
            }
            if (_current == null) return "";
            return (_current.PublishProfileName ?? "").Trim();
        }

        private void ApplyPublishSelectionsToProfile()
        {
            if (_current == null) return;
            var project = GetPublishProjectPathForDetect();
            _current.PublishProjectPath = string.IsNullOrWhiteSpace(project) ? "" : project.Trim();
            if (cmbPublishProfile == null || cmbPublishProfile.Items.Count == 0)
                _current.PublishProfileName = "";
            else
                _current.PublishProfileName = GetSelectedPublishProfileName();
        }

        private void cmbPublishProject_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoadingUi) return;
            RefreshPublishProfileCombo();
            ApplyPublishSelectionsToProfile();
            RefreshPublishPathFromSolution();
            NotifyUserProfileDirty();
        }

        private void cmbPublishProfile_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (IsLoadingUi) return;
            ApplyPublishSelectionsToProfile();
            RefreshPublishPathFromSolution();
            NotifyUserProfileDirty();
        }

        /// <summary>Crea PublishUrl (solution) se configurato.</summary>
        private void EnsureProfileDirectories()
        {
            if (_current == null || _progress == null) return;
            try
            {
                _progress.Begin("Preparazione cartelle");
                _progress.Report(20, "Verifica cartelle…");
                string publishDir = null;
                try { publishDir = LocalPublishService.GetPublishDirectory(_current); }
                catch { /* nessun pubxml */ }
                _progress.Report(50, "Creazione cartelle mancanti…");
                if (!string.IsNullOrWhiteSpace(publishDir) && PathHelper.EnsureDirectory(publishDir))
                    Log("Cartella publish/FTP local (solution) creata: " + publishDir);
                _progress.Report(75, "Cartelle ok");
                _store.EnsureStore();
                _progress.Report(100, "Cartelle pronte");
                _progress.EndSuccess("Cartelle pronte");
            }
            catch (Exception ex)
            {
                _progress.EndFailure(ex.Message);
            }
        }

        private void RefreshProfileList(string selectName)
        {
            BeginLoadingUi();
            try
            {
                cmbSolutions.Items.Clear();
                var profileNames = _store.ListProfiles()
                    .Select(p => p.SolutionName)
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                foreach (var profileName in profileNames)
                {
                    cmbSolutions.Items.Add(profileName);
                }
                if (!string.IsNullOrWhiteSpace(selectName))
                {
                    var idx = cmbSolutions.Items.IndexOf(selectName);
                    if (idx < 0)
                    {
                        cmbSolutions.Items.Insert(0, selectName);
                        idx = 0;
                    }
                    cmbSolutions.SelectedIndex = idx;
                }
            }
            finally
            {
                EndLoadingUi();
                ApplyProfileComboLock();
            }
        }

        private void BindProfileToUi()
        {
            _profileUi.BindProfileToUi(_profileForm, _ftpTabs, _profileBindHooks);
            _ = ReloadGitHubRemoteComboAsync();
        }

        private void ApplyUiToProfile()
        {
            ApplyPublishSelectionsToProfile();
            _profileUi.ApplyUiToProfile(_profileForm, _ftpTabs);
            SaveCopyGrid();
        }

        private void btnSave_Click(object sender, RoutedEventArgs e)
        {
            SaveCurrent();
        }

        private void btnSaveAs_Click(object sender, RoutedEventArgs e)
        {
            SaveAsCurrent();
        }

        private bool SaveAsCurrent()
        {
            if (_current == null)
            {
                Log("Salva come: nessuna soluzione selezionata.");
                MessageBox.Show(this, "Seleziona un profilo prima di usare «Salva come».", "Salva come",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }
            if (_operations.WorkflowRunning)
            {
                MessageBox.Show(this, "Attendi la fine dell'operazione in corso.", "Salva come",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            var currentName = (_current.SolutionName ?? "").Trim();
            var suggested = string.IsNullOrWhiteSpace(currentName) ? "profilo-copia" : currentName + "-copia";
            var typed = PromptProfileName(suggested);
            if (typed == null) return false;
            var newName = SolutionScanner.SanitizeFileName(typed.Trim());
            if (string.IsNullOrWhiteSpace(newName))
            {
                MessageBox.Show(this, "Nome profilo non valido.", "Salva come", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            if (string.Equals(newName, currentName, StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show(this, "Il nome coincide con il profilo corrente. Usa «Salva Profilo».",
                    "Salva come", MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }
            if (!_store.Exists(newName))
            {
                string quota;
                if (!ProfileQuotaGuard.CanCreateProfile(_store, out quota))
                {
                    MessageBox.Show(this, quota, "Salva come", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }
            }
            if (_store.Exists(newName))
            {
                var ask = MessageBox.Show(this,
                    "Esiste già un profilo «" + newName + "». Sovrascrivere?",
                    "Salva come",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning,
                    MessageBoxResult.No);
                if (ask != MessageBoxResult.Yes) return false;
            }
            try
            {
                ApplyUiToProfile();
                var clone = CloneProfile(_current, newName);
                _store.Save(clone);
                try
                {
                    new TransferSnapshotStore().CopyProfileSnapshots(currentName, newName);
                }
                catch (Exception snapEx)
                {
                    Log("Avviso: copia snapshot non riuscita: " + snapEx.Message);
                }
                HideProfileSaveBadge();
                LoadProfile(clone, "Profilo salvato come: " + _store.GetProfilePath(clone.SolutionName));
                SetProfileSaveBadgeSaved();
                return true;
            }
            catch (Exception ex)
            {
                LogError("ERRORE salva come: " + ex.Message);
                MessageBox.Show(this, ex.Message, "Salva come", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private static SolutionProfile CloneProfile(SolutionProfile source, string newName)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            var json = NetPublisher.Services.Json.NetPublisherJson.Serialize(source);
            var clone = NetPublisher.Services.Json.NetPublisherJson.Deserialize<SolutionProfile>(json);
            if (clone == null)
                throw new InvalidOperationException("Impossibile duplicare il profilo.");
            var now = DateTime.UtcNow.ToString("o");
            clone.ProfileId = Guid.NewGuid().ToString();
            clone.SolutionName = newName;
            clone.CreationDate = now;
            clone.LastUsed = now;
            clone.IsActive = true;
            return clone;
        }

        private string PromptProfileName(string initial)
        {
            var dlg = new Window
            {
                Title = "Salva come",
                SizeToContent = SizeToContent.WidthAndHeight,
                MinWidth = 360,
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
            var panel = new StackPanel { MinWidth = 320 };
            panel.Children.Add(new TextBlock { Text = "Nome nuovo profilo:", Margin = new Thickness(0, 0, 0, 6) });
            var box = new TextBox { Text = initial ?? "" };
            panel.Children.Add(box);
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0)
            };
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

        private void btnDeleteProfile_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null || string.IsNullOrWhiteSpace(_current.SolutionName))
            {
                MessageBox.Show(this, "Nessun profilo attivo da eliminare.", "Elimina profilo", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (_operations.WorkflowRunning)
            {
                MessageBox.Show(this, "Attendi la fine dell'operazione in corso.", "Elimina profilo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var name = _current.SolutionName;
            var ask = MessageBox.Show(this,
                "Eliminare il profilo «" + name + "»?\n\nVerranno rimossi dal database il profilo e i relativi snapshot FTP (non la solution).",
                "Elimina profilo",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);
            if (ask != MessageBoxResult.Yes) return;
            try
            {
                var deleted = _store.Delete(name);
                if (!deleted)
                    MessageBox.Show(this, "File profilo non trovato.", "Elimina profilo", MessageBoxButton.OK, MessageBoxImage.Information);
                else
                    Log("Profilo eliminato: " + name);
                PublishFreshnessStore.Clear(name);
                _preferences.ClearLastSolution();
                ClearActiveProfile();
                RefreshProfileList(null);
                SetStatusReady("Profilo eliminato");
            }
            catch (Exception ex)
            {
                LogError("ERRORE eliminazione: " + ex.Message);
                MessageBox.Show(this, ex.Message, "Errore eliminazione", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ClearActiveProfile()
        {
            _profileUi.ProfileUiReady = false;
            _current = null;
            HideProfileSaveBadge();
            BeginLoadingUi();
            try
            {
                txtSolutionPath.Text = "";
                cmbPublishProject.Items.Clear();
                cmbPublishProject.IsEnabled = false;
                if (cmbPublishProfile != null)
                {
                    cmbPublishProfile.Items.Clear();
                    cmbPublishProfile.IsEnabled = false;
                }
                cmbSolutions.ToolTip = null;
                cmbSolutions.SelectedIndex = -1;
                txtPublishPath.Text = "";
                txtPublishPath.IsReadOnly = false;
                RefreshPublishOutdatedBadge();
                RefreshReadmeLinks();
                _ftpTabs.Clear();
                txtGitRepo.Text = "";
                txtGitRemoteUrl.Text = "";
                txtGitRemote.Text = "";
                txtGitBranch.Text = "";
                lblGitStatus.Text = "—";
                if (chkGitSources != null) chkGitSources.IsChecked = true;
                if (chkGitRelease != null) chkGitRelease.IsChecked = true;
                chkGitCommit.IsChecked = false;
                _copyTargets.Clear();
                chkGitPush.IsChecked = false;
                chkGitTag.IsChecked = false;
                txtGitCommitMsg.Text = "";
                txtGitTagPrefix.Text = "";
                if (chkShowTabCopia != null) chkShowTabCopia.IsChecked = true;
                if (chkShowTabCompleto != null) chkShowTabCompleto.IsChecked = true;
                if (chkShowTabCompresso != null) chkShowTabCompresso.IsChecked = true;
                if (chkShowTabGit != null) chkShowTabGit.IsChecked = true;
                ApplyTabVisibilityFromUi();
                RefreshFtpExplorerConnectState();
            }
            finally
            {
                EndLoadingUi();
            }
        }

        private bool SaveCurrent()
        {
            if (_current == null)
            {
                Log("Salva profilo: nessuna soluzione selezionata.");
                return false;
            }
            try
            {
                ApplyUiToProfile();
                _store.Save(_current);
                RememberLastProfile();
                SetProfileSaveBadgeSaved();
                Log("Profilo salvato: " + _store.GetProfilePath(_current.SolutionName));
                return true;
            }
            catch (Exception ex)
            {
                LogError("ERRORE salvataggio: " + ex.Message);
                SetProfileSaveBadgeModified();
                return false;
            }
        }

        /// <summary>Blocca se manca la soluzione.</summary>
        private bool CanDistribute(string title)
        {
            if (_current == null)
            {
                MessageBox.Show(this, "Seleziona una soluzione.", title, MessageBoxButton.OK, MessageBoxImage.Information);
                return false;
            }
            ApplyUiToProfile();
            return true;
        }

        /// <summary>Pubblica con il profilo Visual Studio e mostra fasi e dettagli nella barra.</summary>
        private async void btnPublishProject_Click(object sender, RoutedEventArgs e)
        {
            if (!CanDistribute("Pubblica"))
                return;
            MostraTabLogOperazioni();
            await RunOperationAsync("Pubblica", async (p, log, ct) =>
            {
                _progress.Begin("Pubblicazione");
                await VisualStudioPublishService.PublishDefaultProjectAsync(p, log, ct, _progress.ReportPhase);
                _progress.EndSuccess("Pubblicazione completata");
            });
        }

        private async void btnRunWorkflow_Click(object sender, RoutedEventArgs e)
        {
            if (!CanDistribute("Distribuisci"))
                return;
            ApplyUiToProfile();
            if (!await ConfirmGitHubReleaseConfigAsync("Distribuisci").ConfigureAwait(true))
                return;
            MostraTabLogOperazioni();
            await RunOperationAsync("Distribuisci", (p, log, ct) => _workflow.RunFullWorkflowAsync(p, _progress, log, ct));
        }

        private async void btnFtpFull_Click(object sender, RoutedEventArgs e)
        {
            if (!CanDistribute("Distribuisci Completo"))
                return;
            MostraTabLogOperazioni();
            await RunFtpTargetAsync(
                _current != null ? _current.Ftp : null,
                "Completo",
                FtpTransferMode.Full);
        }

        private async void btnFtpZip_Click(object sender, RoutedEventArgs e)
        {
            if (!CanDistribute("Distribuisci Compresso"))
                return;
            MostraTabLogOperazioni();
            await RunFtpTargetAsync(
                _current != null ? _current.FtpZip : null,
                "Compresso",
                FtpTransferMode.Zip);
        }

        /// <summary>Copia subito Pubblicato in tutte le cartelle della griglia.</summary>
        private async void btnDistributeCopy_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null)
            {
                MessageBox.Show(this, "Seleziona una soluzione.", "Distribuisci Copia", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            CommitCopyGrid();
            ApplyUiToProfile();
            if (SolutionProfile.ListCopyPaths(_current).Count == 0)
            {
                MessageBox.Show(this, "Imposta almeno una cartella di Copia Locale.", "Distribuisci Copia", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (!CanDistribute("Distribuisci Copia"))
                return;
            MostraTabLogOperazioni();
            await RunOperationAsync("Distribuisci Copia", (p, log, ct) => _workflow.RunCopyAsync(p, _progress, log, ct));
        }

        /// <summary>Aggiunge una riga vuota nella griglia Copia Locale.</summary>
        private void btnCopyAdd_Click(object sender, RoutedEventArgs e)
        {
            var row = new CopyTarget();
            _copyTargets.Add(row);
            gridCopyTargets.SelectedItem = row;
            gridCopyTargets.ScrollIntoView(row);
            NotifyUserProfileDirty();
        }

        /// <summary>Rimuove la riga selezionata della griglia Copia Locale.</summary>
        private void btnCopyRemove_Click(object sender, RoutedEventArgs e)
        {
            var row = gridCopyTargets.SelectedItem as CopyTarget;
            if (row == null) return;
            _copyTargets.Remove(row);
            NotifyUserProfileDirty();
        }

        /// <summary>Sceglie la cartella della riga selezionata.</summary>
        private void btnCopyBrowse_Click(object sender, RoutedEventArgs e)
        {
            var row = gridCopyTargets.SelectedItem as CopyTarget;
            if (row == null)
            {
                MessageBox.Show(this, "Seleziona una riga.", "Copia Locale", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = "Cartella di Copia Locale";
                dlg.ShowNewFolderButton = true;
                var current = (row.Path ?? "").Trim();
                if (!string.IsNullOrWhiteSpace(current) && Directory.Exists(current))
                    dlg.SelectedPath = current;
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                row.Path = dlg.SelectedPath;
                NotifyUserProfileDirty();
            }
        }

        /// <summary>Scrive la griglia nel profilo, scartando il vecchio percorso singolo.</summary>
        private void SaveCopyGrid()
        {
            if (_current == null) return;
            CommitCopyGrid();
            _current.CopyTargets = new System.Collections.Generic.List<CopyTarget>();
            foreach (var row in _copyTargets)
                _current.CopyTargets.Add(new CopyTarget { Path = row != null ? row.Path : "" });
            _current.CopyPath = "";
            _current.CopyEnabled = false;
        }

        /// <summary>Riempie la griglia dai percorsi del profilo.</summary>
        private void LoadCopyGrid()
        {
            SolutionProfile.PrepareCopyTargets(_current);
            _copyTargets.Clear();
            if (_current == null || _current.CopyTargets == null) return;
            foreach (var row in _current.CopyTargets)
                _copyTargets.Add(new CopyTarget { Path = row != null ? row.Path : "" });
        }

        private void CommitCopyGrid()
        {
            if (gridCopyTargets == null) return;
            gridCopyTargets.CommitEdit(DataGridEditingUnit.Cell, true);
            gridCopyTargets.CommitEdit(DataGridEditingUnit.Row, true);
        }

        private void btnFtpOrphans_Click(object sender, RoutedEventArgs e)
        {
            OpenOrphanWindow(OrphanCleanupMode.Completo);
        }

        private void btnFtpZipOrphans_Click(object sender, RoutedEventArgs e)
        {
            OpenOrphanWindow(OrphanCleanupMode.Compresso);
        }

        private void btnGitOrphans_Click(object sender, RoutedEventArgs e)
        {
            OpenOrphanWindow(OrphanCleanupMode.Git);
        }

        private void OpenOrphanWindow(string mode)
        {
            if (_current == null)
            {
                MessageBox.Show(this, "Seleziona una soluzione.", "Orfani", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (_operations.WorkflowRunning)
            {
                MessageBox.Show(this, "Attendi la fine dell'operazione in corso.", "Orfani",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            ApplyUiToProfile();
            var dlg = new OrphanCleanupWindow(_current, _connections, mode, Log);
            dlg.Owner = this;
            dlg.ShowDialog();
        }

        private async System.Threading.Tasks.Task RunFtpTargetAsync(FtpConfig ftp, string label, string mode)
        {
            if (ftp == null)
            {
                MessageBox.Show(this, "Configurazione FTP assente.", label, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            await RunOperationAsync(label, (p, log, ct) =>
                _workflow.RunFtpAsync(p, ftp, label, mode, _progress, log, ct));
        }

        private async void btnGitInit_Click(object sender, RoutedEventArgs e)
        {
            await RunGitCommandAsync("Git init", (p, log, ct) => _git.InitAsync(p, _progress, log, ct));
        }

        private async void btnGitRemove_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null)
            {
                MessageBox.Show(this, "Seleziona una soluzione.", "Rimuovi Git", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            ApplyUiToProfile();
            var repo = (_current.Git?.RepositoryPath ?? "").Trim();
            if (string.IsNullOrWhiteSpace(repo))
                repo = GitPublishService.SuggestRepositoryPath(_current.SolutionPath);
            var ask = MessageBox.Show(this,
                "Rimuovere Git dalla cartella?\n\n" + repo + "\n\nVerrà eliminata solo la cartella .git (cronologia/remote locali). I file del progetto restano.",
                "Rimuovi Git",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);
            if (ask != MessageBoxResult.Yes) return;
            await RunGitCommandAsync("Rimuovi Git", (p, log, ct) => _git.RemoveAsync(p, _progress, log, ct));
        }

        private async void btnGitRemote_Click(object sender, RoutedEventArgs e)
        {
            await RunGitCommandAsync("Git remote", (p, log, ct) => _git.ConfigureRemoteAsync(p, _progress, log, ct));
        }

        private async void btnGitUpdate_Click(object sender, RoutedEventArgs e)
        {
            await RunGitCommandAsync("Git aggiorna", (p, log, ct) => _git.UpdateAsync(p, _progress, log, ct));
        }

        private async void btnGitStatus_Click(object sender, RoutedEventArgs e)
        {
            await RunGitCommandAsync("Git stato", (p, log, ct) => _git.StatusAsync(p, _progress, log, ct));
        }

        private void btnGitRepos_Click(object sender, RoutedEventArgs e)
        {
            ShowGitHubReposWindow();
        }

        private void ShowGitHubReposWindow()
        {
            var preferred = GetSelectedGitConnectionId();
            var dlg = new GitHubReposWindow(_gitConnections)
            {
                Owner = this,
                PreferredConnectionId = preferred
            };
            var ok = dlg.ShowDialog() == true && dlg.AppliedToProfile;
            // Sempre ricarica la combo (crea/rinomina/elimina anche senza «Usa in scheda»).
            _ = ReloadGitHubRemoteComboAsync();
            if (!ok || string.IsNullOrWhiteSpace(dlg.SelectedCloneUrl))
                return;
            BeginLoadingUi();
            try
            {
                txtGitRemoteUrl.Text = dlg.SelectedCloneUrl.Trim();
                if (!string.IsNullOrWhiteSpace(dlg.SelectedDefaultBranch)
                    && string.IsNullOrWhiteSpace(txtGitBranch.Text))
                    txtGitBranch.Text = dlg.SelectedDefaultBranch.Trim();
            }
            finally
            {
                EndLoadingUi();
            }
            SelectGitHubRemoteByUrl(dlg.SelectedCloneUrl.Trim());
            Log("URL remoto impostato da Repository GitHub: " + dlg.SelectedCloneUrl.Trim());
        }

        /// <summary>Esegue Sorgenti e/o Release secondo le checkbox del profilo.</summary>
        private async void btnGitDistribute_Click(object sender, RoutedEventArgs e)
        {
            if (!CanDistribute("Distribuisci GitHub"))
                return;
            ApplyUiToProfile();
            if (_current?.Git == null || (!_current.Git.WantsSources() && !_current.Git.WantsRelease()))
            {
                MessageBox.Show(this,
                    "Spunta almeno una voce: Sorgenti e/o Release.",
                    "Distribuisci GitHub", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (!await ConfirmGitHubReleaseConfigAsync("Distribuisci GitHub").ConfigureAwait(true))
                return;
            MostraTabLogOperazioni();
            await RunGitCommandAsync("Distribuisci GitHub", (p, log, ct) =>
                _workflow.RunGitDistributeAsync(p, _progress, log, ct));
        }

        /// <summary>
        /// Alert prima di Release: URL/PAT e repo non vuoto (oppure attiva Sorgenti nello stesso passaggio).
        /// </summary>
        private async System.Threading.Tasks.Task<bool> ConfirmGitHubReleaseConfigAsync(string titolo)
        {
            if (_current?.Git == null || !_current.Git.Enabled || !_current.IsShowTabGit())
                return true;
            if (!_current.Git.WantsRelease())
                return true;

            var remote = (_current.Git.RemoteUrl ?? "").Trim();
            if (string.IsNullOrWhiteSpace(remote))
            {
                MessageBox.Show(this,
                    "Release GitHub richiede l’URL remoto del repository (scheda Git → Repository GitHub / URL remoto).",
                    titolo, MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            GitHubRepoProbeResult probe;
            try
            {
                BeginLoadingUi();
                probe = await new GitHubReleaseService()
                    .ProbeRepositoryAsync(_current, System.Threading.CancellationToken.None)
                    .ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this,
                    "Impossibile verificare il repository GitHub:\n" + ex.Message,
                    titolo, MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            finally
            {
                EndLoadingUi();
            }

            if (!string.IsNullOrWhiteSpace(probe.ConfigError))
            {
                MessageBox.Show(this, probe.ConfigError, titolo, MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            if (!probe.IsEmpty || _current.Git.WantsSources())
                return true;

            var repo = string.IsNullOrWhiteSpace(probe.OwnerRepo) ? remote : probe.OwnerRepo;
            var answer = MessageBox.Show(this,
                "Il repository GitHub «" + repo + "» è vuoto (nessun commit).\n\n"
                + "Senza almeno un commit GitHub rifiuta la creazione della Release.\n\n"
                + "Attivare anche «Sorgenti» e continuare? (consigliato)\n"
                + "Sì = spunta Sorgenti e procede · No = annulla",
                titolo + " — configurazione",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);
            if (answer != MessageBoxResult.Yes)
                return false;

            if (chkGitSources != null)
                chkGitSources.IsChecked = true;
            if (_current.Git != null)
                _current.Git.DistributeSources = true;
            ApplyUiToProfile();
            Log("GitHub: attivata spunta Sorgenti (repository vuoto — necessario prima della Release).");
            return true;
        }

        private async System.Threading.Tasks.Task RunGitCommandAsync(
            string name,
            Func<SolutionProfile, Action<string>, System.Threading.CancellationToken, System.Threading.Tasks.Task> action)
        {
            await RunOperationAsync(name, action);
            if (_current != null)
            {
                BeginLoadingUi();
                try
                {
                    var fromPath = GitPublishService.SuggestRepositoryPath(_current.SolutionPath);
                    if (!string.IsNullOrWhiteSpace(fromPath))
                    {
                        if (_current.Git == null) _current.Git = new GitConfig();
                        _current.Git.RepositoryPath = fromPath;
                        txtGitRepo.Text = fromPath;
                    }
                    if (!string.IsNullOrWhiteSpace(_current.Git?.RemoteUrl) && string.IsNullOrWhiteSpace(txtGitRemoteUrl.Text))
                        txtGitRemoteUrl.Text = _current.Git.RemoteUrl;
                }
                finally { EndLoadingUi(); }
                await RefreshGitStatusUiAsync(silent: false).ConfigureAwait(true);
            }
        }

        private async System.Threading.Tasks.Task RefreshGitStatusUiAsync(bool silent)
        {
            if (_current == null || _git == null || lblGitStatus == null) return;
            BeginLoadingUi();
            try
            {
                // Non ApplyUiToProfile qui: in bind asincrono azzererebbe sezioni UI non ancora scritte.
                // Usa lo stato già in _current (dopo BindProfileToUi / Salva).
                Action<string> log = silent ? (Action<string>)null : Log;
                var state = await _git.ProbeAsync(_current, log, System.Threading.CancellationToken.None).ConfigureAwait(true);
                // Repository resta allineato alla Path soluzione (non al probe di altri path).
                var fromPath = GitPublishService.SuggestRepositoryPath(_current.SolutionPath);
                if (!string.IsNullOrWhiteSpace(fromPath))
                    txtGitRepo.Text = fromPath;
                if (state.HasRemote && !string.IsNullOrWhiteSpace(state.RemoteUrl) &&
                    string.IsNullOrWhiteSpace(txtGitRemoteUrl.Text))
                    txtGitRemoteUrl.Text = state.RemoteUrl;
                if (!string.IsNullOrWhiteSpace(state.Branch) && string.IsNullOrWhiteSpace(txtGitBranch.Text))
                    txtGitBranch.Text = state.Branch;
                var marks =
                    (state.HasGit ? "✓ .git" : "✗ .git") + "  " +
                    (state.HasRemote ? "✓ remote" : "✗ remote") + "  " +
                    (state.IsClean ? "✓ pulito" : "● modifiche") +
                    (string.IsNullOrWhiteSpace(state.Branch) ? "" : "  · " + state.Branch);
                lblGitStatus.Text = marks;
                lblGitStatus.Foreground = state.HasGit
                    ? (state.HasRemote ? AppTheme.SuccessBrush : AppTheme.WarningBrush)
                    : AppTheme.ForegroundMutedBrush;
            }
            catch (Exception ex)
            {
                lblGitStatus.Text = "Stato non disponibile: " + ex.Message;
                lblGitStatus.Foreground = AppTheme.WarningBrush;
            }
            finally
            {
                EndLoadingUi();
            }
        }

        private async System.Threading.Tasks.Task RunOperationAsync(
            string name,
            Func<SolutionProfile, Action<string>, System.Threading.CancellationToken, System.Threading.Tasks.Task> action)
        {
            await _operations.RunOperationAsync(
                this,
                _current,
                name,
                ApplyUiToProfile,
                RememberLastProfile,
                SetStatusReady,
                SetStatusError,
                Log,
                LogError,
                _progress,
                _operationTargets,
                action);
            RefreshPublishOutdatedBadge();
        }

        private void SetOperationButtonsEnabled(bool enabled)
        {
            _operations.SetOperationButtonsEnabled(_operationTargets, enabled);
        }

        private void RefreshReadmeLinks()
        {
            ApplyUiToProfileForReadmePaths();
            UpdateReadmeLink(lnkReadmeEn, ReadmeAiService.ResolveReadmePath(_current, ReadmeAiService.FileNameEn), ReadmeAiService.FileNameEn);
            UpdateReadmeLink(lnkReadmeIt, ReadmeAiService.ResolveReadmePath(_current, ReadmeAiService.FileNameIt), ReadmeAiService.FileNameIt);
        }

        private void ApplyUiToProfileForReadmePaths()
        {
            if (_current == null) return;
            if (_current.Git == null) _current.Git = new GitConfig();
            _current.Git.RepositoryPath = GitPublishService.SuggestRepositoryPath(_current.SolutionPath);
            if (txtGitRepo != null)
                txtGitRepo.Text = _current.Git.RepositoryPath ?? "";
        }

        private static void UpdateReadmeLink(Hyperlink link, string path, string fileName)
        {
            if (link == null) return;
            var exists = !string.IsNullOrWhiteSpace(path) && File.Exists(path);
            link.Inlines.Clear();
            link.Inlines.Add(new Run((exists ? "✓ " : "✗ ") + fileName));
            // Sempre cliccabile: se manca, il click spiega come generarli (non spegnere il link).
            link.IsEnabled = true;
            link.Foreground = exists ? AppTheme.SuccessBrush : AppTheme.ForegroundMutedBrush;
            link.ToolTip = string.IsNullOrWhiteSpace(path)
                ? "Repository non impostato (scheda Git)"
                : (exists ? "Apri: " + path : "File assente: " + path + " — usa Gestisci README");
            link.Tag = path ?? "";
        }

        private void lnkReadmeEn_Click(object sender, RoutedEventArgs e)
        {
            OpenReadmeFromLink(lnkReadmeEn);
        }

        private void lnkReadmeIt_Click(object sender, RoutedEventArgs e)
        {
            OpenReadmeFromLink(lnkReadmeIt);
        }

        private void OpenReadmeFromLink(Hyperlink link)
        {
            var path = link != null ? (link.Tag as string ?? "") : "";
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                MessageBox.Show(this, "File README non trovato.\nUsa «Gestisci README» per crearli o generarli con l'AI.",
                    "README", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = path,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                LogError("Apertura README: " + ex.Message);
                MessageBox.Show(this, ex.Message, "README", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void btnManageReadme_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null)
            {
                MessageBox.Show(this, "Seleziona una soluzione.", "README", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            ApplyUiToProfile();
            ApplyUiToProfileForReadmePaths();
            var dlg = new ReadmeEditorWindow(
                _current,
                _readmeAi,
                () => _preferences?.Current ?? AppPreferences.CreateDefault(),
                Log)
            {
                Owner = this
            };
            dlg.ShowDialog();
            RefreshReadmeLinks();
        }

        private void BrowseFile(TextBox target, string title, string filter)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = title,
                Filter = filter,
                CheckFileExists = true
            };
            var current = target.Text.Trim();
            if (!string.IsNullOrWhiteSpace(current))
            {
                try
                {
                    var dir = Path.GetDirectoryName(current);
                    if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir))
                        dlg.InitialDirectory = dir;
                    if (File.Exists(current))
                        dlg.FileName = current;
                }
                catch { /* ignore */ }
            }
            if (dlg.ShowDialog(this) != true) return;
            target.Text = dlg.FileName;
            NotifyUserProfileDirty();
        }

        private void BrowseFolder(TextBox target, string description)
        {
            using (var dlg = new System.Windows.Forms.FolderBrowserDialog())
            {
                dlg.Description = description;
                dlg.ShowNewFolderButton = true;
                var current = target.Text.Trim();
                if (!string.IsNullOrWhiteSpace(current))
                {
                    try
                    {
                        var full = Path.IsPathRooted(current)
                            ? current
                            : Path.GetFullPath(Path.Combine(
                                string.IsNullOrWhiteSpace(txtSolutionPath.Text)
                                    ? ProfileStore.GetExecutableDirectory()
                                    : (Path.GetDirectoryName(txtSolutionPath.Text) ?? ProfileStore.GetExecutableDirectory()),
                                current));
                        if (Directory.Exists(full))
                            dlg.SelectedPath = full;
                    }
                    catch { /* ignore path resolve */ }
                }
                if (dlg.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
                target.Text = dlg.SelectedPath;
                NotifyUserProfileDirty();
            }
        }

        private void lnkPublishPath_Click(object sender, RoutedEventArgs e)
        {
            OpenPublishFolderInExplorer();
        }

        private void OpenPublishFolderInExplorer()
        {
            var path = VisualStudioPublishService.NormalizePublishDirectory(
                txtPublishPath != null ? txtPublishPath.Text : "");
            if (string.IsNullOrWhiteSpace(path) && _current != null)
                path = LocalPublishService.TryGetPublishDirectory(_current);
            if (string.IsNullOrWhiteSpace(path) || path.StartsWith("(", StringComparison.Ordinal))
            {
                MessageBox.Show(this, "Percorso di pubblicazione non disponibile.", "NetPublisher",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (!Directory.Exists(path))
            {
                MessageBox.Show(this, "La cartella di pubblicazione non esiste.\n\n" + path, "NetPublisher",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            try
            {
                Process.Start("explorer.exe", path);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "NetPublisher", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void btnOpenPublishPath_Click(object sender, RoutedEventArgs e)
        {
            if (txtPublishPath != null && !txtPublishPath.IsReadOnly)
            {
                BrowseFolder(txtPublishPath, "Seleziona cartella di pubblicazione");
                var selected = (txtPublishPath.Text ?? "").Trim();
                if (!string.IsNullOrWhiteSpace(selected) && !Directory.Exists(selected))
                {
                    var create = MessageBox.Show(this,
                        "La cartella non esiste. Crearla?\n\n" + selected,
                        "Percorso pubblicazione",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question,
                        MessageBoxResult.Yes);
                    if (create == MessageBoxResult.Yes)
                        PathHelper.EnsureDirectory(selected);
                }
                return;
            }
            var path = txtPublishPath?.Text?.Trim();
            if (string.IsNullOrWhiteSpace(path) || path.StartsWith("(", StringComparison.Ordinal))
            {
                MessageBox.Show(this, "Percorso di pubblicazione non disponibile.", "NetPublisher",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (!Directory.Exists(path))
                PathHelper.EnsureDirectory(path);
            Process.Start("explorer.exe", path);
        }

        private void btnOpenStatusline_Click(object sender, RoutedEventArgs e)
        {
            var sln = _current != null ? (_current.SolutionPath ?? "").Trim() : "";
            if (string.IsNullOrWhiteSpace(sln) || !File.Exists(sln))
            {
                MessageBox.Show(this, "Nessuna soluzione selezionata o file .sln/.slnx non trovato.",
                    "Apri cartella soluzione", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            string folder;
            try { folder = Path.GetDirectoryName(sln) ?? ""; }
            catch { folder = ""; }
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                MessageBox.Show(this, "Cartella della soluzione non trovata.",
                    "Apri cartella soluzione", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            Process.Start("explorer.exe", folder);
        }

        private void btnBrowsePublishProject_Click(object sender, RoutedEventArgs e)
        {
            if (_current == null || string.IsNullOrWhiteSpace(_current.SolutionPath) || !File.Exists(_current.SolutionPath))
            {
                MessageBox.Show(this, "Seleziona prima una soluzione.",
                    "Progetto", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Progetti .NET (*.csproj;*.vbproj)|*.csproj;*.vbproj|C# (*.csproj)|*.csproj|VB.NET (*.vbproj)|*.vbproj|Tutti i file (*.*)|*.*",
                Title = "Seleziona progetto da pubblicare"
            };
            try
            {
                var slnDir = Path.GetDirectoryName(_current.SolutionPath) ?? "";
                if (!string.IsNullOrWhiteSpace(slnDir) && Directory.Exists(slnDir))
                    dlg.InitialDirectory = slnDir;
                var currentProj = GetPublishProjectPathForDetect();
                if (!string.IsNullOrWhiteSpace(currentProj) && File.Exists(currentProj))
                {
                    dlg.InitialDirectory = Path.GetDirectoryName(currentProj) ?? dlg.InitialDirectory;
                    dlg.FileName = Path.GetFileName(currentProj);
                }
            }
            catch { /* ignore */ }
            if (dlg.ShowDialog(this) != true) return;
            ApplyManualPublishProject(dlg.FileName);
        }

        private void ApplyManualPublishProject(string projectPath)
        {
            if (string.IsNullOrWhiteSpace(projectPath) || !File.Exists(projectPath))
            {
                MessageBox.Show(this, "File progetto non trovato.",
                    "Progetto", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!SolutionBuildDetector.IsSupportedProjectFile(projectPath))
            {
                MessageBox.Show(this, "Seleziona un file .csproj o .vbproj.",
                    "Progetto", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            string full;
            try { full = Path.GetFullPath(projectPath); }
            catch
            {
                MessageBox.Show(this, "Percorso progetto non valido.",
                    "Progetto", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (cmbPublishProject == null) return;
            BeginLoadingUi();
            try
            {
                ComboBoxItem existing = null;
                foreach (var obj in cmbPublishProject.Items)
                {
                    if (!(obj is ComboBoxItem item)) continue;
                    var tag = item.Tag as string;
                    if (string.IsNullOrWhiteSpace(tag)) continue;
                    try
                    {
                        if (string.Equals(Path.GetFullPath(tag), full, StringComparison.OrdinalIgnoreCase))
                        {
                            existing = item;
                            break;
                        }
                    }
                    catch { /* ignore */ }
                }
                if (existing == null)
                {
                    existing = new ComboBoxItem
                    {
                        Content = Path.GetFileName(full),
                        Tag = full,
                        ToolTip = full
                    };
                    cmbPublishProject.Items.Add(existing);
                    cmbPublishProject.IsEnabled = true;
                }
                cmbPublishProject.SelectedItem = existing;
            }
            finally
            {
                EndLoadingUi();
            }
            RefreshPublishProfileCombo();
            ApplyPublishSelectionsToProfile();
            RefreshPublishPathFromSolution();
            NotifyUserProfileDirty();
        }

        private void MainWindow_Closing(object sender, CancelEventArgs e)
        {
            if (!ConfirmLeaveDirtyProfile())
            {
                e.Cancel = true;
                return;
            }
            //PersistSessionState();
        }

        private void SetIdleStatusText(string text)
        {
            if (lblStatusIdle == null) return;
            lblStatusIdle.Text = string.IsNullOrWhiteSpace(text) ? "Pronto" : text;
        }

        private void SetStatusReady(string detail)
        {
            if (_progress != null && !_progress.IsBusy)
                _progress.ResetIdle(detail);
            else
                SetIdleStatusText(detail);
        }

        private void SetStatusError(string detail)
        {
            if (_progress != null && !_progress.IsBusy)
                _progress.ResetIdle(detail);
            else
                SetIdleStatusText(detail);
        }

        private void Log(string message)
        {
            AppendLogLine(message, false);
        }

        private void LogError(string message)
        {
            AppendLogLine(message, true);
        }

        private void AppendLogLine(string message, bool isError)
        {
            if (!Dispatcher.CheckAccess())
            {
                // Invoke (non BeginInvoke): mantiene l'ordine rispetto a ProcessProgress.SafeLog.
                try { Dispatcher.Invoke(new Action(() => AppendLogLine(message, isError))); }
                catch (Exception) { }
                return;
            }
            var line = DateTime.Now.ToString("HH:mm:ss") + "  " + (isError ? "[ERRORE] " : "") + message;
            Brush fg;
            Brush bg;
            GetLogLineAppearance(message, isError, out fg, out bg);
            var run = new Run(line) { Foreground = fg };
            var para = new Paragraph(run) { Margin = new Thickness(0, 0, 0, 1) };
            if (bg != null)
                para.Background = bg;
            txtLog.Document.Blocks.Add(para);
            txtLog.ScrollToEnd();
        }

        private static void GetLogLineAppearance(string message, bool isError, out Brush foreground, out Brush background)
        {
            background = null;
            var body = (message ?? "").TrimStart();
            if (body.IndexOf("cartella solo remota conservata", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                foreground = AppTheme.LogLineTextOnLightBrush;
                background = AppTheme.LogSkipBackgroundBrush;
                return;
            }
            if (body.IndexOf("PULISCI HOSTING:", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                foreground = AppTheme.LogLineTextOnLightBrush;
                background = AppTheme.LogCleanHostingBackgroundBrush;
                return;
            }
            if (isError || body.StartsWith("✕")
                || body.IndexOf(": error ", StringComparison.OrdinalIgnoreCase) >= 0
                || body.IndexOf(" error MSB", StringComparison.OrdinalIgnoreCase) >= 0
                || body.IndexOf(" error CS", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                foreground = AppTheme.LogLineTextOnErrorBrush;
                background = AppTheme.LogErrorBackgroundBrush;
                return;
            }
            if (body.StartsWith("↷"))
            {
                foreground = Brushes.Black;
                background = AppTheme.LogSkipBackgroundBrush;
                return;
            }
            if (body.StartsWith("✓"))
            {
                foreground = Brushes.Black;
                background = AppTheme.LogTransferredBackgroundBrush;
                return;
            }
            foreground = AppTheme.ForegroundBrush;
        }

        private void StyleFtpOpenInExplorerButton(Button btn)
        {
            if (btn == null) return;
            btn.ClearValue(Button.TagProperty);
            GlyphButtonHelper.Set(btn, "\uE838", "");
            AppTheme.ApplyIconButton(btn);
            btn.ToolTip = "Apri la finestra Esplora FTP in questa cartella remota";
            btn.Height = 28;
            btn.MinHeight = 28;
            btn.MaxHeight = 28;
            btn.Padding = new Thickness(6, 2, 8, 2);
            btn.VerticalAlignment = VerticalAlignment.Center;
        }

        private async void btnFtpOpenInExplorer_Click(object sender, RoutedEventArgs e)
        {
            await OpenFtpExplorerFromPublicationTabAsync(_ftpTabs.Full).ConfigureAwait(true);
        }

        private async void btnFtpZipOpenInExplorer_Click(object sender, RoutedEventArgs e)
        {
            await OpenFtpExplorerFromPublicationTabAsync(_ftpTabs.Zip).ConfigureAwait(true);
        }

        /// <summary>Apre la finestra Esplora FTP, centrata, sulla connessione del tab.</summary>
        private async System.Threading.Tasks.Task OpenFtpExplorerFromPublicationTabAsync(FtpTabControls tab)
        {
            if (tab == null) return;
            if (!tab.TryResolveFtpForBrowse(out var resolved, out var error))
            {
                MessageBox.Show(this, error, (tab.TabTitle ?? "FTP") + " — Esplora FTP", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            var path = FtpConnection.NormalizeRemotePath(resolved.RemotePath);
            if (_ftpExplorerWindow == null)
            {
                _ftpExplorerWindow = new FtpExplorerWindow(_connections, Log);
                _ftpExplorerWindow.Owner = this;
                _ftpExplorerWindow.Closed += (s, ev) =>
                {
                    if (ReferenceEquals(_ftpExplorerWindow, s))
                        _ftpExplorerWindow = null;
                };
                _ftpExplorerWindow.Show();
            }
            else
            {
                if (_ftpExplorerWindow.WindowState == WindowState.Minimized)
                    _ftpExplorerWindow.WindowState = WindowState.Normal;
                _ftpExplorerWindow.Activate();
            }
            await _ftpExplorerWindow.OpenAtAsync(resolved.ConnectionId ?? "", path).ConfigureAwait(true);
        }
    }
}
