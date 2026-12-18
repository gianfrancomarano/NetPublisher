using System.Collections.Generic;
using AgentAiHelper.Models;
using AgentAiHelper.Services;

namespace NetPublisher.Models
{
    /// <summary>Preferenze e comandi globali (tabella Preferences in NetPublisher.db).</summary>
    public sealed class AppPreferences
    {
        public const string DefaultFtpTempSuffix = ".np-tmp";
        public const string DefaultFtpOldSuffix = ".np-old";
        public const int DefaultFtpMaxUploadAttempts = 3;
        public const int DefaultFtpRetrySleepMs = 400;
        public const int DefaultFtpConnectTimeoutMs = 30000;
        public const int DefaultFtpReadTimeoutMs = 60000;
        public const int DefaultFtpDataConnectTimeoutMs = 30000;
        public const int DefaultFtpRetryAttempts = 3;

        public const string DefaultGitScriptInit = "init";

        public const string DefaultGitScriptUpdate =
            "fetch {remote}\r\n"
            + "pull --ff-only {remote} {branch}";

        public const string DefaultGitScriptStatus =
            "status\r\n"
            + "remote -v";

        public const string DefaultGitScriptTransfer =
            "add .\r\n"
            + "commit -m {message}\r\n"
            + "branch -M {branch}\r\n"
            + "push -u --progress {remote} {branch}";

        /// <summary>Legacy JSON: non usato (NetPublisher non compila la solution).</summary>
        public string DefaultConfiguration { get; set; } = "";
        /// <summary>Config AI cloud (README e altri usi). Nessun default provider hardcoded.</summary>
        public string AiProviderType { get; set; } = "";
        public string AiBaseUrl { get; set; } = "";
        public string AiModelId { get; set; } = "";
        public string AiApiKey { get; set; } = "";
        public float AiTemperature { get; set; } = 0.2f;
        public int AiTimeoutSeconds { get; set; } = 180;
        public int AiMaxTokens { get; set; } = 8192;
        /// <summary>Legacy: migrato in AiApiKey.</summary>
        public string DeepSeekApiKey { get; set; } = "";
        /// <summary>Legacy: migrato in AiMaxTokens.</summary>
        public int DeepSeekMaxTokens { get; set; } = 8192;
        /// <summary>GitHub/Git PAT per push/fetch/pull HTTPS.</summary>
        public string GitPersonalAccessToken { get; set; } = "";

        /// <summary>FTP: valori fissi usati dal codice (non editabili in Comandi).</summary>
        public string FtpTempSuffix { get; set; } = DefaultFtpTempSuffix;
        public string FtpOldSuffix { get; set; } = DefaultFtpOldSuffix;
        public int FtpMaxUploadAttempts { get; set; } = DefaultFtpMaxUploadAttempts;
        public int FtpRetrySleepMs { get; set; } = DefaultFtpRetrySleepMs;
        public int FtpConnectTimeoutMs { get; set; } = DefaultFtpConnectTimeoutMs;
        public int FtpReadTimeoutMs { get; set; } = DefaultFtpReadTimeoutMs;
        public int FtpDataConnectTimeoutMs { get; set; } = DefaultFtpDataConnectTimeoutMs;
        public int FtpRetryAttempts { get; set; } = DefaultFtpRetryAttempts;

        public string GitExePath { get; set; } = "";
        /// <summary>Percorso di node.exe. Vuoto = Node di Visual Studio, poi PATH.</summary>
        public string NodeExePath { get; set; } = "";
        /// <summary>Script CLI per bottone Init (una riga = argomenti dopo git).</summary>
        public string GitScriptInit { get; set; } = DefaultGitScriptInit;
        /// <summary>Script CLI per bottone Aggiorna.</summary>
        public string GitScriptUpdate { get; set; } = DefaultGitScriptUpdate;
        /// <summary>Script CLI per bottone Stato.</summary>
        public string GitScriptStatus { get; set; } = DefaultGitScriptStatus;
        /// <summary>Script CLI della fase sorgenti della Pubblicazione Completa (dopo preflight C#). «add .» pubblica tutti i sorgenti rispettando il .gitignore.</summary>
        public string GitScriptTransfer { get; set; } = DefaultGitScriptTransfer;

        /// <summary>Elegante, Dark o System. Vuoto = Elegante.</summary>
        public string TemaInterfaccia { get; set; } = "";

        /// <summary>Sessione UI: ultima solution aperta.</summary>
        public string LastSolutionName { get; set; } = "";
        public string LastSolutionPath { get; set; } = "";
        /// <summary>Sessione UI: larghezza colonna log (splitter).</summary>
        public double MainSplitLogWidth { get; set; }
        /// <summary>Sessione UI: larghezze colonne delle griglie dati (ridimensionamento persistente).</summary>
        public List<GridColumnLayout> GridColumns { get; set; } = new List<GridColumnLayout>();

        public static AppPreferences CreateDefault()
        {
            var prefs = new AppPreferences();
            prefs.ResetCommandsToDefaults();
            return prefs;
        }

        /// <summary>Ripristina solo path/script Git (non FTP).</summary>
        public void ResetCommandsToDefaults()
        {
            GitExePath = "";
            NodeExePath = "";
            GitScriptInit = DefaultGitScriptInit;
            GitScriptUpdate = DefaultGitScriptUpdate;
            GitScriptStatus = DefaultGitScriptStatus;
            GitScriptTransfer = DefaultGitScriptTransfer;
        }

        public AppPreferences Clone()
        {
            return new AppPreferences
            {
                DefaultConfiguration = DefaultConfiguration ?? "",
                AiProviderType = AiProviderType ?? "",
                AiBaseUrl = AiBaseUrl ?? "",
                AiModelId = AiModelId ?? "",
                AiApiKey = AiApiKey ?? "",
                AiTemperature = AiTemperature,
                AiTimeoutSeconds = AiTimeoutSeconds,
                AiMaxTokens = AiMaxTokens <= 0 ? 8192 : AiMaxTokens,
                DeepSeekApiKey = DeepSeekApiKey ?? "",
                DeepSeekMaxTokens = DeepSeekMaxTokens <= 0 ? 8192 : DeepSeekMaxTokens,
                GitPersonalAccessToken = GitPersonalAccessToken ?? "",
                FtpTempSuffix = FtpTempSuffix ?? "",
                FtpOldSuffix = FtpOldSuffix ?? "",
                FtpMaxUploadAttempts = FtpMaxUploadAttempts,
                FtpRetrySleepMs = FtpRetrySleepMs,
                FtpConnectTimeoutMs = FtpConnectTimeoutMs,
                FtpReadTimeoutMs = FtpReadTimeoutMs,
                FtpDataConnectTimeoutMs = FtpDataConnectTimeoutMs,
                FtpRetryAttempts = FtpRetryAttempts,
                GitExePath = GitExePath ?? "",
                NodeExePath = NodeExePath ?? "",
                GitScriptInit = GitScriptInit ?? "",
                GitScriptUpdate = GitScriptUpdate ?? "",
                GitScriptStatus = GitScriptStatus ?? "",
                GitScriptTransfer = GitScriptTransfer ?? "",
                TemaInterfaccia = TemaInterfaccia ?? "",
                LastSolutionName = LastSolutionName ?? "",
                LastSolutionPath = LastSolutionPath ?? "",
                MainSplitLogWidth = MainSplitLogWidth,
                GridColumns = CopyGridColumns(GridColumns)
            };
        }

        /// <summary>Migra DeepSeek* legacy verso Ai* se i nuovi campi sono vuoti.</summary>
        public void MigraAiLegacySeServe()
        {
            if (string.IsNullOrWhiteSpace(AiApiKey) && !string.IsNullOrWhiteSpace(DeepSeekApiKey))
                AiApiKey = DeepSeekApiKey.Trim();
            if (AiMaxTokens <= 0 && DeepSeekMaxTokens > 0)
                AiMaxTokens = DeepSeekMaxTokens;
            if (AiMaxTokens <= 0)
                AiMaxTokens = 8192;
            if (AiTimeoutSeconds <= 0)
                AiTimeoutSeconds = 180;
            if (AiTemperature < 0f || AiTemperature > 1f)
                AiTemperature = 0.2f;
            DeepSeekApiKey = AiApiKey ?? "";
            DeepSeekMaxTokens = AiMaxTokens;
        }

        public ConsultaAiConfig ToConsultaAiConfig()
        {
            MigraAiLegacySeServe();
            var tipo = ServizioCatalogoProviderCloudConsultaAi.NormalizzaTipoProvider(AiProviderType);
            var modelId = ServizioAdattamentoModelloConsultaAi.NormalizzaIdModello(AiModelId);
            if (string.IsNullOrWhiteSpace(modelId))
                modelId = (AiModelId ?? "").Trim();
            return new ConsultaAiConfig
            {
                ProviderType = tipo,
                BaseUrl = (AiBaseUrl ?? "").Trim(),
                ModelId = modelId,
                ApiKey = (AiApiKey ?? "").Trim(),
                Temperature = AiTemperature,
                TimeoutSeconds = AiTimeoutSeconds > 0 ? AiTimeoutSeconds : 180,
                MaxTokens = AiMaxTokens > 0 ? AiMaxTokens : 8192,
                OrigineCredenziali = OrigineCredenzialiConsultaAi.Utente
            };
        }

        public void ApplicaConsultaAiConfig(ConsultaAiConfig cfg)
        {
            if (cfg == null)
                return;
            AiProviderType = (cfg.ProviderType ?? "").Trim();
            AiBaseUrl = (cfg.BaseUrl ?? "").Trim();
            AiModelId = (cfg.ModelId ?? "").Trim();
            AiApiKey = (cfg.ApiKey ?? "").Trim();
            AiTemperature = cfg.Temperature;
            AiTimeoutSeconds = cfg.TimeoutSeconds > 0 ? cfg.TimeoutSeconds : 180;
            AiMaxTokens = cfg.MaxTokens is > 0 ? cfg.MaxTokens.Value : 8192;
            DeepSeekApiKey = AiApiKey;
            DeepSeekMaxTokens = AiMaxTokens;
        }

        private static List<GridColumnLayout> CopyGridColumns(List<GridColumnLayout> source)
        {
            var result = new List<GridColumnLayout>();
            if (source == null) return result;
            foreach (var item in source)
            {
                if (item != null)
                    result.Add(item.Copy());
            }
            return result;
        }
    }
}
