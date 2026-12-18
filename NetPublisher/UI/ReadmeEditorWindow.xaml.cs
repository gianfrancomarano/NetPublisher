using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using AgentAiHelper.Models;
using NetPublisher.Models;
using NetPublisher.Services;

namespace NetPublisher.UI
{
    public partial class ReadmeEditorWindow : Window
    {
        private readonly SolutionProfile _profile;
        private readonly ReadmeAiService _readmeAi;
        private readonly Func<AppPreferences> _getPrefs;
        private readonly Action<string> _log;
        private string _pathEn = "";
        private string _pathIt = "";
        private bool _busy;

        public ReadmeEditorWindow(
            SolutionProfile profile,
            ReadmeAiService readmeAi,
            Func<AppPreferences> getPrefs,
            Action<string> log)
        {
            InitializeComponent();
            _profile = profile ?? throw new ArgumentNullException(nameof(profile));
            _readmeAi = readmeAi ?? throw new ArgumentNullException(nameof(readmeAi));
            _getPrefs = getPrefs ?? throw new ArgumentNullException(nameof(getPrefs));
            _log = log;
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            AlignEditorTopLeft(txtReadmeEn);
            AlignEditorTopLeft(txtReadmeIt);
            LoadFromDisk();
        }

        private static void AlignEditorTopLeft(System.Windows.Controls.TextBox box)
        {
            if (box == null) return;
            box.VerticalContentAlignment = VerticalAlignment.Top;
            box.HorizontalContentAlignment = HorizontalAlignment.Left;
            box.TextAlignment = TextAlignment.Left;
            box.VerticalAlignment = VerticalAlignment.Stretch;
            box.HorizontalAlignment = HorizontalAlignment.Stretch;
            box.ClearValue(System.Windows.FrameworkElement.HeightProperty);
        }

        private void ResolvePaths()
        {
            var repo = ReadmeAiService.ResolveRepoDirectory(_profile);
            if (string.IsNullOrWhiteSpace(repo))
            {
                lblRepoPath.Text = "Repository non impostato (scheda Git).";
                _pathEn = "";
                _pathIt = "";
                return;
            }
            if (!Directory.Exists(repo))
                Directory.CreateDirectory(repo);
            _pathEn = Path.Combine(repo, ReadmeAiService.FileNameEn);
            _pathIt = Path.Combine(repo, ReadmeAiService.FileNameIt);
            lblRepoPath.Text = "Cartella: " + repo
                + Environment.NewLine
                + StatusFile(ReadmeAiService.FileNameEn, _pathEn)
                + "   "
                + StatusFile(ReadmeAiService.FileNameIt, _pathIt);
        }

        private static string StatusFile(string name, string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return "✗ " + name + " (assente)";
            try
            {
                var len = new FileInfo(path).Length;
                return "✓ " + name + " (" + len + " byte)";
            }
            catch
            {
                return "✓ " + name;
            }
        }

        private void LoadFromDisk()
        {
            ResolvePaths();
            txtReadmeEn.Text = ReadFileOrEmpty(_pathEn);
            txtReadmeIt.Text = ReadFileOrEmpty(_pathIt);
            var enLen = (txtReadmeEn.Text ?? "").Length;
            var itLen = (txtReadmeIt.Text ?? "").Length;
            SetStatusBar(0, "Pronto",
                "EN " + enLen + " car. · IT " + itLen + " car."
                + (enLen == 0 && itLen == 0 ? " — file vuoti o assenti: usa Genera AI." : ""),
                showBar: false);
        }

        private string ReadFileOrEmpty(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return "";
            try
            {
                // UTF-8 con BOM o senza; fallback ANSI se serve.
                var bytes = File.ReadAllBytes(path);
                if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                    return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
                var text = Encoding.UTF8.GetString(bytes);
                if (text.IndexOf('\uFFFD') >= 0)
                    text = Encoding.Default.GetString(bytes);
                return text;
            }
            catch (Exception ex)
            {
                _log?.Invoke("Lettura README fallita (" + path + "): " + ex.Message);
                return "";
            }
        }

        private void btnReload_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            LoadFromDisk();
        }

        private void btnSave_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            if (string.IsNullOrWhiteSpace(_pathEn) || string.IsNullOrWhiteSpace(_pathIt))
            {
                MessageBox.Show(this, "Repository non impostato.", "README",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            try
            {
                var dir = Path.GetDirectoryName(_pathEn);
                if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllText(_pathEn, NormalizeNewlines(txtReadmeEn.Text), Encoding.UTF8);
                File.WriteAllText(_pathIt, NormalizeNewlines(txtReadmeIt.Text), Encoding.UTF8);
                SetStatusBar(100, "Salvato", "Salvati: README.md e README.it.md", showBar: false);
                _log?.Invoke("README salvati manualmente: " + dir);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "README", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async void btnGenerateAi_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            if (string.IsNullOrWhiteSpace(ReadmeAiService.ResolveRepoDirectory(_profile)))
            {
                MessageBox.Show(this, "Imposta il percorso Repository nella scheda Git.",
                    "Genera AI", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var prefs = _getPrefs() ?? AppPreferences.CreateDefault();
            prefs.MigraAiLegacySeServe();
            var locale = prefs.ToConsultaAiConfig();
            ConsultaAiConfig cfg;
            try
            {
                cfg = await SoftStoreAiHost.ResolveConfigAsync(locale, CancellationToken.None).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Genera AI", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!SoftStoreAiHost.ConfigUtenteCompleta(cfg))
            {
                MessageBox.Show(this,
                    "Config AI incompleta: in Preferenze → Servizio AI imposta Provider, URL, modello e chiave.\nUsa «Test servizio» per verificare.",
                    "Genera AI", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SetBusy(true);
            SetStatusBar(1, "Generazione AI", "Lettura a pezzi → EN → traduzione IT…", showBar: true);

            try
            {
                await _readmeAi.GenerateBothAsync(
                    _profile,
                    cfg,
                    line =>
                    {
                        _log?.Invoke(line);
                        UpdateStatusFromLog(line);
                    },
                    (pct, phase) => UpdateStatusFromPhase(pct, phase),
                    CancellationToken.None,
                    forceOverwrite: true).ConfigureAwait(true);
                ResolvePaths();
                LoadFromDisk();
                SetStatusBar(100, "Completato", "README.md e README.it.md aggiornati.", showBar: true);
            }
            catch (Exception ex)
            {
                SetStatusBar(0, "Errore", "Generazione AI fallita: " + ex.Message, showBar: true);
                MessageBox.Show(this, ex.Message, "Genera AI", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void UpdateStatusFromPhase(int percent, string phase)
        {
            void Apply()
            {
                string title;
                string detail;
                SplitPhase(phase, out title, out detail);
                SetStatusBar(percent,
                    string.IsNullOrWhiteSpace(title) ? "Generazione AI" : title,
                    string.IsNullOrWhiteSpace(detail) ? (phase ?? "") : detail,
                    showBar: true);
            }
            RunOnUi(Apply);
        }

        private void UpdateStatusFromLog(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            void Apply()
            {
                lblStatus.Text = line.Trim();
            }
            RunOnUi(Apply);
        }

        private void SetStatusBar(int percent, string phase, string detail, bool showBar)
        {
            void Apply()
            {
                var pct = percent;
                if (pct < 0) pct = 0;
                if (pct > 100) pct = 100;
                lblStatusPhase.Text = phase ?? "";
                lblStatus.Text = detail ?? "";
                if (showBar)
                {
                    barStatus.Visibility = Visibility.Visible;
                    barStatus.Value = pct;
                    lblStatusPercent.Text = pct + "%";
                }
                else
                {
                    barStatus.Visibility = Visibility.Collapsed;
                    barStatus.Value = 0;
                    lblStatusPercent.Text = "";
                }
            }
            RunOnUi(Apply);
        }

        private void RunOnUi(Action action)
        {
            if (action == null) return;
            if (Dispatcher.CheckAccess())
                action();
            else
                Dispatcher.BeginInvoke(action);
        }

        private static void SplitPhase(string raw, out string title, out string detail)
        {
            title = raw ?? "";
            detail = "";
            if (string.IsNullOrWhiteSpace(raw)) return;
            var nl = raw.IndexOf('\n');
            if (nl < 0)
            {
                title = raw.Trim();
                return;
            }
            title = raw.Substring(0, nl).Trim();
            detail = raw.Substring(nl + 1).Trim();
            if (detail.StartsWith("\r", StringComparison.Ordinal))
                detail = detail.Substring(1).Trim();
        }

        private void btnClose_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            DialogResult = true;
            Close();
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            btnGenerateAi.IsEnabled = !busy;
            btnSave.IsEnabled = !busy;
            btnReload.IsEnabled = !busy;
            btnClose.IsEnabled = !busy;
            txtReadmeEn.IsReadOnly = busy;
            txtReadmeIt.IsReadOnly = busy;
        }

        private static string NormalizeNewlines(string text)
        {
            if (text == null) return "";
            return text.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", Environment.NewLine);
        }
    }
}
