using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AgentAiHelper;
using AgentAiHelper.Models;
using AgentAiHelper.Providers;
using AgentAiHelper.Services;
using NetPublisher.Models;

namespace NetPublisher.Services
{
    public sealed class ReadmeAiService
    {
        public const string FileNameEn = "README.md";
        public const string FileNameIt = "README.it.md";
        /// <summary>Cap tokens README: risposte più corte = generazione molto più rapida.</summary>
        public const int DefaultMaxTokens = 4096;
        public const int FastMaxTokens = 4096;
        private readonly ConsultaAiProviderFactory _providers =
            ConsultaAiProviderFactory.ConProviderEspliciti(new HttpConsultaAiProvider());

        public static string ResolveRepoDirectory(SolutionProfile profile)
        {
            if (profile == null) return "";
            var repo = (profile.Git?.RepositoryPath ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(repo))
                return Path.GetFullPath(repo);
            return GitPublishService.SuggestRepositoryPath(profile.SolutionPath);
        }

        public static string ResolveReadmePath(SolutionProfile profile, string fileName)
        {
            var repo = ResolveRepoDirectory(profile);
            if (string.IsNullOrWhiteSpace(repo)) return "";
            return Path.Combine(repo, fileName);
        }

        public static int ClampMaxTokens(int value)
        {
            if (value < 1024) return DefaultMaxTokens;
            // README: non superare FastMaxTokens anche se Preferenze ha valori alti.
            if (value > FastMaxTokens) return FastMaxTokens;
            return value;
        }

        public async Task GenerateBothAsync(
            SolutionProfile profile,
            ConsultaAiConfig config,
            Action<string> log,
            Action<int, string> reportProgress,
            CancellationToken ct,
            bool forceOverwrite = false)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (config == null) throw new ArgumentNullException(nameof(config));
            if (string.IsNullOrWhiteSpace(config.BaseUrl) || string.IsNullOrWhiteSpace(config.ModelId))
                throw new InvalidOperationException(
                    "Config AI incompleta (URL e modello). Impostala in Preferenze → Servizio AI.");
            if (string.IsNullOrWhiteSpace(config.ApiKey))
                throw new InvalidOperationException(
                    "API key assente. Impostala in Preferenze → Servizio AI (o usa la prova SoftStore).");
            var repo = ResolveRepoDirectory(profile);
            if (string.IsNullOrWhiteSpace(repo))
                throw new InvalidOperationException("Imposta il percorso Repository nella scheda Git.");
            if (!Directory.Exists(repo))
                Directory.CreateDirectory(repo);
            var pathEn = Path.Combine(repo, FileNameEn);
            var pathIt = Path.Combine(repo, FileNameIt);
            if (!forceOverwrite
                && (File.Exists(pathEn) || File.Exists(pathIt))
                && !ConfirmOverwrite(pathEn, pathIt))
                throw new OperationCanceledException("Generazione README annullata.");
            config.MaxTokens = ClampMaxTokens(config.MaxTokens ?? DefaultMaxTokens);
            ConsultaAiHostBootstrap.Settings.UseCustomConsultaAi = true;
            ConsultaAiHostBootstrap.Settings.SystemPrompt = BuildSystemPrompt();
            ConsultaAiHostBootstrap.Settings.UserConfig = config;
            var etichetta = string.IsNullOrWhiteSpace(config.ProviderType) ? "AI" : config.ProviderType.Trim();

            reportProgress?.Invoke(1, "Genera README · " + etichetta + Environment.NewLine + "Lettura soluzione a pezzi…");
            log?.Invoke("Passo 1/3 — Lettura soluzione a pezzi…");
            var context = await BuildProjectContextAsync(profile, log, (pct, detail) =>
            {
                reportProgress?.Invoke(pct, "Genera README · " + etichetta + Environment.NewLine + detail);
            }, ct).ConfigureAwait(false);

            // EN con corpus, poi IT = traduzione senza reinviare i sorgenti (molto più veloce).
            reportProgress?.Invoke(12, "Genera README · " + etichetta + Environment.NewLine + "README.md (EN)…");
            log?.Invoke("Passo 2/3 — " + etichetta + " (" + config.ModelId + "): EN da sorgenti, poi IT traduzione.");
            var en = await GenerateFullDocumentAsync(config, context, english: true, ct).ConfigureAwait(false);
            reportProgress?.Invoke(55, "Genera README · " + etichetta + Environment.NewLine
                + "README.md ricevuto (" + (en != null ? en.Length : 0) + " car.)");
            log?.Invoke(etichetta + " " + FileNameEn + " ricevuto (" + (en != null ? en.Length : 0) + " car.).");

            reportProgress?.Invoke(60, "Genera README · " + etichetta + Environment.NewLine + "README.it.md (traduzione)…");
            var it = await TranslateDocumentAsync(config, en, ct).ConfigureAwait(false);
            reportProgress?.Invoke(92, "Genera README · " + etichetta + Environment.NewLine
                + "README.it.md ricevuto (" + (it != null ? it.Length : 0) + " car.)");
            log?.Invoke(etichetta + " " + FileNameIt + " ricevuto (" + (it != null ? it.Length : 0) + " car.).");

            reportProgress?.Invoke(98, "Genera README · " + etichetta + Environment.NewLine + "Salvataggio file…");
            log?.Invoke("Passo 3/3 — Salvataggio README.md e README.it.md…");
            File.WriteAllText(pathEn, (en ?? "").Trim() + Environment.NewLine, Encoding.UTF8);
            File.WriteAllText(pathIt, (it ?? "").Trim() + Environment.NewLine, Encoding.UTF8);
            log?.Invoke("Scritto: " + pathEn + " (" + (en != null ? en.Length : 0) + " caratteri)");
            log?.Invoke("Scritto: " + pathIt + " (" + (it != null ? it.Length : 0) + " caratteri)");
            reportProgress?.Invoke(100, "Genera README · " + etichetta + Environment.NewLine + "Completato");
        }

        /// <summary>
        /// Scrive README minimi se mancano (senza AI).
        /// </summary>
        public static void EnsureMinimalReadmeFiles(string repoPath, string solutionName, Action<string> log)
        {
            WriteMinimalReadmeFilesCore(repoPath, solutionName, log, overwrite: false);
        }

        /// <summary>
        /// Sovrascrive sempre README minimi (senza AI).
        /// </summary>
        public static void WriteMinimalReadmeFiles(string repoPath, string solutionName, Action<string> log)
        {
            WriteMinimalReadmeFilesCore(repoPath, solutionName, log, overwrite: true);
        }

        private static void WriteMinimalReadmeFilesCore(
            string repoPath, string solutionName, Action<string> log, bool overwrite)
        {
            if (string.IsNullOrWhiteSpace(repoPath)) return;
            if (!Directory.Exists(repoPath))
                Directory.CreateDirectory(repoPath);
            var name = string.IsNullOrWhiteSpace(solutionName) ? "Project" : solutionName.Trim();
            var pathEn = Path.Combine(repoPath, FileNameEn);
            var pathIt = Path.Combine(repoPath, FileNameIt);
            if (overwrite || !File.Exists(pathEn))
            {
                File.WriteAllText(pathEn,
                    "# " + name + Environment.NewLine + Environment.NewLine
                    + "Functional and commercial report (operational manual)." + Environment.NewLine + Environment.NewLine
                    + "Generate with NetPublisher → GitHub → Manage README → Genera AI (requires AI service)." + Environment.NewLine,
                    Encoding.UTF8);
                log?.Invoke((overwrite ? "Scritto" : "Creato") + " README minimo: " + pathEn);
            }
            if (overwrite || !File.Exists(pathIt))
            {
                File.WriteAllText(pathIt,
                    "# " + name + Environment.NewLine + Environment.NewLine
                    + "Relazione funzionale e commerciale (manuale operativo)." + Environment.NewLine + Environment.NewLine
                    + "Genera con NetPublisher → GitHub → Gestisci README → Genera AI (richiede servizio AI)." + Environment.NewLine,
                    Encoding.UTF8);
                log?.Invoke((overwrite ? "Scritto" : "Creato") + " README minimo: " + pathIt);
            }
        }

        private async Task<string> GenerateFullDocumentAsync(
            ConsultaAiConfig config,
            string projectContext,
            bool english,
            CancellationToken ct)
        {
            var prompt = BuildFullDocumentPrompt(english);
            return await AskAsync(config, projectContext, prompt, ct).ConfigureAwait(false);
        }

        /// <summary>Traduce il Markdown EN in italiano senza reinviare il corpus sorgenti.</summary>
        private async Task<string> TranslateDocumentAsync(
            ConsultaAiConfig config,
            string englishMarkdown,
            CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(englishMarkdown))
                throw new InvalidOperationException("Documento EN assente: impossibile produrre README.it.md.");
            var prompt = "Traduci in italiano il Markdown seguente. "
                + "Mantieni struttura, titoli e tono. Non aggiungere sezioni. "
                + "Output SOLO il Markdown italiano, senza prefazione e senza fence."
                + Environment.NewLine + Environment.NewLine
                + englishMarkdown.Trim();
            // Contesto documenti vuoto: solo traduzione del testo già generato.
            return await AskAsync(config, "", prompt, ct).ConfigureAwait(false);
        }

        private static string BuildFullDocumentPrompt(bool english)
        {
            var lang = english ? "English" : "Italian";
            var fileName = english ? FileNameEn : FileNameIt;
            var sb = new StringBuilder();
            sb.AppendLine("Scrivi una relazione funzionale/commerciale breve in Markdown.");
            sb.AppendLine("Lingua: " + lang + " → " + fileName + ". Solo contesto documenti.");
            sb.AppendLine("OBIETTIVO: cosa fa, per chi, flussi d'uso, valore commerciale. NON README da developer.");
            sb.AppendLine("REGOLE: niente path/host/secret; non inventare moduli; tono professionale.");
            sb.AppendLine("LUNGHEZZA: 60–100 righe (compatto, niente ripetizioni).");
            sb.AppendLine("STRUTTURA: H1+sintesi; scopo; funzioni; flussi operativi; moduli; pubblicazione se c'è; benefici.");
            sb.Append("GENERA ORA IL DOCUMENTO INTERO (solo Markdown).");
            return sb.ToString();
        }

        private static string BuildSystemPrompt()
        {
            return "You write short functional/commercial manuals for C# / .NET products in Markdown. "
                + "Use only the provided excerpts. Output ONLY the document (no preamble, no outer fence). "
                + "No developer README fluff. No paths, hosts, or secrets. "
                + "Be concise: prefer clarity over length.";
        }

        private static bool ConfirmOverwrite(string pathEn, string pathIt)
        {
            var msg = "Sovrascrivere i README esistenti?\n\n"
                + (File.Exists(pathEn) ? pathEn + "\n" : "")
                + (File.Exists(pathIt) ? pathIt : "");
            return System.Windows.MessageBox.Show(
                msg, "Genera README",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question,
                System.Windows.MessageBoxResult.No) == System.Windows.MessageBoxResult.Yes;
        }

        private static async Task<string> BuildProjectContextAsync(
            SolutionProfile profile,
            Action<string> log,
            Action<int, string> reportProgress,
            CancellationToken ct)
        {
            var info = TryDetectBuildInfo(profile);
            var repo = ResolveRepoDirectory(profile);
            var sb = new StringBuilder();
            sb.AppendLine("=== METADATI SOLUZIONE ===");
            sb.AppendLine("- Nome soluzione: " + (profile.SolutionName ?? ""));
            sb.AppendLine("- Tipo di progetto: " + DescribeProjectType(info));
            sb.AppendLine("- Target framework: " + DescribeFramework(info));
            sb.AppendLine("- Motore build: " + DescribeEngine(info));
            sb.AppendLine("- Documento richiesto: relazione funzionale + commerciale + manuale operativo");
            sb.AppendLine("- Vincolo: vietati path locali, host privati, credenziali e dettagli macchina");
            sb.AppendLine();
            var corpus = await ReadmeSourceScanner.BuildSourceCorpusAsync(repo, log, reportProgress, ct)
                .ConfigureAwait(false);
            sb.Append(corpus);
            return sb.ToString();
        }

        private static SolutionBuildInfo TryDetectBuildInfo(SolutionProfile profile)
        {
            if (profile == null || string.IsNullOrWhiteSpace(profile.SolutionPath) || !File.Exists(profile.SolutionPath))
                return null;
            try
            {
                var publishProject = (profile.PublishProjectPath ?? "").Trim();
                return SolutionBuildDetector.Detect(
                    profile.SolutionPath,
                    string.IsNullOrWhiteSpace(publishProject) ? null : publishProject);
            }
            catch
            {
                return null;
            }
        }

        private static string DescribeProjectType(SolutionBuildInfo info)
        {
            if (info == null)
                return "Applicazione C# / .NET (tipo non rilevato)";
            if (info.IsSdkWeb)
                return "Applicazione web ASP.NET Core (SDK-style)";
            if (info.IsClassicWebApplication || info.IsWebApplication)
                return "Applicazione web ASP.NET Framework classica";
            if (info.Engine == BuildEngineKind.MsBuild)
                return "Applicazione Desktop / Console .NET Framework";
            return "Applicazione .NET SDK-style (non web)";
        }

        private static string DescribeFramework(SolutionBuildInfo info)
        {
            if (info == null || string.IsNullOrWhiteSpace(info.TargetFramework))
                return "non rilevato";
            return info.TargetFramework.Trim();
        }

        private static string DescribeEngine(SolutionBuildInfo info)
        {
            if (info == null) return "non rilevato";
            return info.Engine == BuildEngineKind.MsBuild ? "MSBuild / Visual Studio" : "dotnet CLI";
        }

        private async Task<string> AskAsync(
            ConsultaAiConfig config,
            string projectContext,
            string userPrompt,
            CancellationToken ct)
        {
            var request = new ConsultaAiRequest
            {
                Config = config,
                Contesto = new ContestoInvioConsultaAi
                {
                    ContestoDocumenti = projectContext,
                    TestoUtenteCorrente = userPrompt
                },
                CancellationToken = ct
            };
            var response = await _providers.InviaAsync(request, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(response))
                throw new InvalidOperationException("Il servizio AI non ha restituito contenuto.");
            var trimmed = response.Trim();
            if (LooksLikeError(trimmed))
                throw new InvalidOperationException(trimmed);
            return StripOuterFence(trimmed);
        }

        /// <summary>True se il testo è un messaggio errore AI (non va scritto nei README).</summary>
        public static bool LooksLikeError(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return true;
            if (ServizioMessaggiErroreConsultaAi.SembraMessaggioErroreApp(text))
                return true;
            var t = text.TrimStart();
            return t.StartsWith("Errore", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("Timeout", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith("Impossibile", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>README già presente ma inutilizzabile (es. errori API concatenati).</summary>
        public static bool IsUnusableReadmeFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return true;
            try
            {
                var text = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(text)) return true;
                if (LooksLikeError(text)) return true;
                var first = FirstNonEmptyLine(text);
                return !string.IsNullOrWhiteSpace(first)
                    && LooksLikeError(first)
                    && text.IndexOf(first, StringComparison.OrdinalIgnoreCase) >= 0
                    && CountOccurrences(text, first) >= 2;
            }
            catch
            {
                return true;
            }
        }

        private static string FirstNonEmptyLine(string text)
        {
            foreach (var line in (text ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var t = line.Trim();
                if (t.Length > 0) return t;
            }
            return "";
        }

        private static int CountOccurrences(string haystack, string needle)
        {
            if (string.IsNullOrEmpty(haystack) || string.IsNullOrEmpty(needle)) return 0;
            var count = 0;
            var idx = 0;
            while (idx < haystack.Length)
            {
                var found = haystack.IndexOf(needle, idx, StringComparison.OrdinalIgnoreCase);
                if (found < 0) break;
                count++;
                idx = found + needle.Length;
            }
            return count;
        }

        private static string StripOuterFence(string markdown)
        {
            if (string.IsNullOrWhiteSpace(markdown)) return "";
            var t = markdown.Trim();
            if (!t.StartsWith("```", StringComparison.Ordinal)) return t;
            var firstNl = t.IndexOf('\n');
            if (firstNl < 0) return t;
            var body = t.Substring(firstNl + 1);
            var end = body.LastIndexOf("```", StringComparison.Ordinal);
            if (end >= 0)
                body = body.Substring(0, end);
            return body.Trim();
        }
    }
}
