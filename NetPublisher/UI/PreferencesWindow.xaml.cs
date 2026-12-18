using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using AgentAiHelper.Services;
using CustomWPFControls.Portable;
using NetPublisher.Models;
using NetPublisher.Services;
using NetPublisher.Themes;

namespace NetPublisher.UI
{
    public partial class PreferencesWindow : Window
    {
        private readonly PreferencesStore _store;
        private AppPreferences _working;
        private bool _aiPronto;

        public AppPreferences SavedPreferences { get; private set; }

        public PreferencesWindow(PreferencesStore store)
        {
            InitializeComponent();
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _working = (_store.Current ?? AppPreferences.CreateDefault()).Clone();
            _working.MigraAiLegacySeServe();
            AppTheme.ApplyBrowseButton(btnBrowseGitExe);
            AppTheme.ApplyBrowseButton(btnBrowseNodeExe);
            PopolaProvider();
            LoadUiFrom(_working);
            _aiPronto = true;
        }

        private sealed class ProviderVoce
        {
            public string Tipo { get; set; } = "";
            public string Etichetta { get; set; } = "";
            public override string ToString() =>
                string.IsNullOrWhiteSpace(Etichetta) ? Tipo : Etichetta;
        }

        private void PopolaProvider()
        {
            comboAiProvider.Items.Clear();
            foreach (var p in ServizioCatalogoProviderCloudConsultaAi.ElencoPreset())
            {
                comboAiProvider.Items.Add(new ProviderVoce
                {
                    Tipo = p.ProviderType,
                    Etichetta = string.IsNullOrWhiteSpace(p.Etichetta) ? p.ProviderType : p.Etichetta
                });
            }
        }

        private void SelezionaProvider(string tipoSalvato)
        {
            var tipo = ServizioCatalogoProviderCloudConsultaAi.NormalizzaTipoProvider(tipoSalvato);
            if (tipo.Length == 0)
            {
                comboAiProvider.SelectedItem = null;
                return;
            }

            foreach (var item in comboAiProvider.Items)
            {
                var voce = item as ProviderVoce;
                if (voce != null
                    && string.Equals(voce.Tipo, tipo, StringComparison.OrdinalIgnoreCase))
                {
                    comboAiProvider.SelectedItem = voce;
                    return;
                }
            }

            comboAiProvider.Items.Insert(0, new ProviderVoce { Tipo = tipo, Etichetta = tipo });
            comboAiProvider.SelectedIndex = 0;
        }

        private string TipoProviderSelezionato()
        {
            var voce = comboAiProvider.SelectedItem as ProviderVoce;
            if (voce != null && !string.IsNullOrWhiteSpace(voce.Tipo))
                return ServizioCatalogoProviderCloudConsultaAi.NormalizzaTipoProvider(voce.Tipo);
            return ServizioCatalogoProviderCloudConsultaAi.NormalizzaTipoProvider(comboAiProvider.Text);
        }

        private void LoadUiFrom(AppPreferences prefs)
        {
            prefs.MigraAiLegacySeServe();
            SelezionaProvider(prefs.AiProviderType);
            txtAiBaseUrl.Text = prefs.AiBaseUrl ?? "";
            var modelId = ServizioAdattamentoModelloConsultaAi.NormalizzaIdModello(prefs.AiModelId);
            txtAiModelId.Text = string.IsNullOrWhiteSpace(modelId) ? (prefs.AiModelId ?? "") : modelId;
            txtAiApiKey.Password = prefs.AiApiKey ?? "";
            txtAiTemperature.Text = prefs.AiTemperature.ToString("0.##", CultureInfo.InvariantCulture);
            txtAiTimeout.Text = (prefs.AiTimeoutSeconds <= 0 ? 180 : prefs.AiTimeoutSeconds).ToString(CultureInfo.InvariantCulture);
            txtAiMaxTokens.Text = (prefs.AiMaxTokens <= 0 ? 8192 : prefs.AiMaxTokens).ToString(CultureInfo.InvariantCulture);
            txtGitExePath.Text = prefs.GitExePath ?? "";
            txtNodeExePath.Text = prefs.NodeExePath ?? "";
        }

        private AppPreferences ReadUi()
        {
            var prefs = (_store.Current ?? AppPreferences.CreateDefault()).Clone();
            prefs.AiProviderType = TipoProviderSelezionato();
            prefs.AiBaseUrl = (txtAiBaseUrl.Text ?? "").Trim();
            var modelId = ServizioAdattamentoModelloConsultaAi.NormalizzaIdModello(txtAiModelId.Text);
            prefs.AiModelId = string.IsNullOrWhiteSpace(modelId) ? (txtAiModelId.Text ?? "").Trim() : modelId;
            prefs.AiApiKey = (txtAiApiKey.Password ?? "").Trim();
            float temp;
            if (!float.TryParse((txtAiTemperature.Text ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out temp)
                || temp < 0f || temp > 1f)
                temp = 0.2f;
            prefs.AiTemperature = temp;
            int timeout;
            if (!int.TryParse((txtAiTimeout.Text ?? "").Trim(), out timeout) || timeout < 30)
                timeout = 180;
            if (timeout > 600) timeout = 600;
            prefs.AiTimeoutSeconds = timeout;
            int maxTok;
            if (!int.TryParse((txtAiMaxTokens.Text ?? "").Trim(), out maxTok) || maxTok < 1024)
                maxTok = 8192;
            if (maxTok > 16384) maxTok = 16384;
            prefs.AiMaxTokens = maxTok;
            prefs.DeepSeekApiKey = prefs.AiApiKey;
            prefs.DeepSeekMaxTokens = prefs.AiMaxTokens;
            prefs.GitExePath = (txtGitExePath.Text ?? "").Trim();
            prefs.NodeExePath = (txtNodeExePath.Text ?? "").Trim();
            return prefs;
        }

        private void ComboAiProvider_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_aiPronto)
                return;
            var voce = comboAiProvider.SelectedItem as ProviderVoce;
            if (voce == null || string.IsNullOrWhiteSpace(voce.Tipo))
                return;
            var preset = ServizioCatalogoProviderCloudConsultaAi.TrovaPerTipo(voce.Tipo);
            if (preset == null)
                return;
            // Non sovrascrivere URL LAN già impostato (OmniRouter/Custom = URL libero).
            if (string.IsNullOrWhiteSpace(txtAiBaseUrl.Text))
            {
                if (!string.IsNullOrWhiteSpace(preset.BaseUrlDefault))
                    txtAiBaseUrl.Text = preset.BaseUrlDefault;
            }
            else if (!preset.ConsenteUrlPersonalizzato
                     && ServizioCatalogoProviderCloudConsultaAi.HostBaseUrlCorrispondePreset(txtAiBaseUrl.Text, preset))
            {
                txtAiBaseUrl.Text = preset.BaseUrlDefault ?? "";
            }
            if (string.IsNullOrWhiteSpace(txtAiModelId.Text) && preset.ModelliSuggeriti != null && preset.ModelliSuggeriti.Count > 0)
                txtAiModelId.Text = preset.ModelliSuggeriti[0];
        }

        private async void btnAiTestService_Click(object sender, RoutedEventArgs e)
        {
            var prefs = ReadUi();
            prefs.MigraAiLegacySeServe();
            var cfg = prefs.ToConsultaAiConfig();
            if (string.IsNullOrWhiteSpace(cfg.BaseUrl) || string.IsNullOrWhiteSpace(cfg.ModelId))
            {
                MessageBox.Show(this,
                    "Imposta Base URL e Model ID prima del test.",
                    "Test servizio",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }
            // Chiave obbligatoria solo fuori da loopback/LAN (OmniRouter locale può restare senza).
            var hostLocale = ServizioValidazioneConfigConsultaAi.SembraEndpointLocale(cfg.BaseUrl);
            if (string.IsNullOrWhiteSpace(cfg.ApiKey) && !hostLocale)
            {
                MessageBox.Show(this,
                    "Manca la chiave API. Inseriscila e riprova.",
                    "Test servizio",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return;
            }

            btnAiTestService.IsEnabled = false;
            lblAiTestStatus.Text = "Test in corso…";
            try
            {
                var etichetta = string.IsNullOrWhiteSpace(prefs.AiProviderType) ? "AI" : prefs.AiProviderType.Trim();
                var risultato = await ServizioVerificaServizioConsultaAi.VerificaAsync(
                    cfg, etichetta, CancellationToken.None).ConfigureAwait(true);
                lblAiTestStatus.Text = risultato.Ok
                    ? "OK — il servizio ha risposto (" + risultato.DurataSecondi.ToString("0.0", CultureInfo.InvariantCulture) + " s)."
                    : "Fallito — controlla chiave, URL e modello.";
                MessageBox.Show(
                    this,
                    risultato.TestoResoconto(),
                    "Test servizio",
                    MessageBoxButton.OK,
                    risultato.Ok ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                var msg = ServizioMessaggiErroreConsultaAi.DaEccezione(ex, prefs.AiProviderType, prefs.AiBaseUrl);
                lblAiTestStatus.Text = "Errore durante il test.";
                MessageBox.Show(this, msg, "Test servizio", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                btnAiTestService.IsEnabled = true;
            }
        }

        private void btnReset_Click(object sender, RoutedEventArgs e)
        {
            _working = AppPreferences.CreateDefault();
            LoadUiFrom(_working);
            lblAiTestStatus.Text = "";
        }

        private void btnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void btnSave_Click(object sender, RoutedEventArgs e)
        {
            var prefs = ReadUi();
            _store.Save(prefs);
            SavedPreferences = prefs;
            DialogResult = true;
            Close();
        }

        private void btnBrowseGitExe_Click(object sender, RoutedEventArgs e)
        {
            BrowseExe(txtGitExePath, "git.exe");
        }

        private void btnBrowseNodeExe_Click(object sender, RoutedEventArgs e)
        {
            BrowseExe(txtNodeExePath, "node.exe");
        }

        private void btnDesktopShortcut_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                DesktopShortcutEnsure.EnsureForHost(Assembly.GetExecutingAssembly());
                MessageBox.Show(
                    this,
                    "Collegamento sul desktop creato o aggiornato.",
                    "Preferenze",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Preferenze", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void BrowseExe(TextBox target, string fileNameHint)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Seleziona " + fileNameHint,
                Filter = "Eseguibili|*.exe|Tutti i file|*.*",
                CheckFileExists = true
            };
            var current = (target.Text ?? "").Trim();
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
        }
    }
}
