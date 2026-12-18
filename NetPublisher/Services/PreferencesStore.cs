using System;
using System.Collections.Generic;
using NetPublisher.Models;
using NetPublisher.Services.Json;

namespace NetPublisher.Services
{
    public sealed class PreferencesStore
    {
        private AppPreferences _current;

        public PreferencesStore()
        {
            NetPublisherDb.EnsureOpened();
        }

        public static PreferencesStore Instance { get; private set; }

        public static void SetInstance(PreferencesStore store)
        {
            Instance = store ?? throw new ArgumentNullException(nameof(store));
        }

        public AppPreferences Current
        {
            get
            {
                if (_current == null)
                    _current = LoadOrDefault();
                return _current;
            }
        }

        /// <summary>Path del database (unico store).</summary>
        public string FilePath => NetPublisherDb.Instance.DatabasePath;

        public bool HasPreferences
        {
            get
            {
                NetPublisherDb.EnsureOpened();
                using (var cmd = NetPublisherDb.Instance.CreateCommand())
                {
                    cmd.CommandText = "SELECT 1 FROM Preferences WHERE Id = 1 LIMIT 1;";
                    return cmd.ExecuteScalar() != null;
                }
            }
        }

        public AppPreferences LoadOrDefault()
        {
            try
            {
                NetPublisherDb.EnsureOpened();
                using (var cmd = NetPublisherDb.Instance.CreateCommand())
                {
                    cmd.CommandText = "SELECT Json FROM Preferences WHERE Id = 1 LIMIT 1;";
                    var scalar = cmd.ExecuteScalar();
                    if (scalar == null || scalar == DBNull.Value)
                        return AppPreferences.CreateDefault();
                    var loaded = NetPublisherJson.Deserialize<AppPreferences>(Convert.ToString(scalar));
                    return Normalize(loaded);
                }
            }
            catch
            {
                return AppPreferences.CreateDefault();
            }
        }

        public void Save(AppPreferences prefs)
        {
            prefs = Normalize(prefs ?? AppPreferences.CreateDefault());
            UpsertRaw(NetPublisherDb.Instance, NetPublisherJson.Serialize(prefs));
            _current = prefs;
        }

        internal static void UpsertRaw(NetPublisherDb db, string json)
        {
            if (db == null) throw new ArgumentNullException(nameof(db));
            if (string.IsNullOrWhiteSpace(json))
                json = NetPublisherJson.Serialize(AppPreferences.CreateDefault());
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = @"
INSERT INTO Preferences(Id, Json) VALUES(1, $j)
ON CONFLICT(Id) DO UPDATE SET Json = excluded.Json;";
                cmd.Parameters.AddWithValue("$j", json);
                cmd.ExecuteNonQuery();
            }
        }

        public void Reload()
        {
            _current = LoadOrDefault();
        }

        public void SaveLastSolution(string solutionName, string solutionPath)
        {
            var prefs = Current.Clone();
            prefs.LastSolutionName = solutionName ?? "";
            prefs.LastSolutionPath = solutionPath ?? "";
            Save(prefs);
        }

        public void SaveMainSplitLogWidth(double width)
        {
            if (width <= 0) return;
            var prefs = Current.Clone();
            prefs.MainSplitLogWidth = width;
            Save(prefs);
        }

        public void SaveSession(string solutionName, string solutionPath, double splitLogWidth)
        {
            var prefs = Current.Clone();
            if (!string.IsNullOrWhiteSpace(solutionName))
                prefs.LastSolutionName = solutionName.Trim();
            if (!string.IsNullOrWhiteSpace(solutionPath))
                prefs.LastSolutionPath = solutionPath.Trim();
            if (splitLogWidth > 0)
                prefs.MainSplitLogWidth = splitLogWidth;
            Save(prefs);
        }

        public void ClearLastSolution()
        {
            var prefs = Current.Clone();
            prefs.LastSolutionName = "";
            prefs.LastSolutionPath = "";
            Save(prefs);
        }

        /// <summary>Larghezze colonne persistite per lo schema di colonne indicato.</summary>
        public IList<GridColumnLayout> GetGridColumns(string grid)
        {
            var result = new List<GridColumnLayout>();
            if (string.IsNullOrWhiteSpace(grid)) return result;
            var prefs = Current;
            if (prefs.GridColumns == null) return result;
            foreach (var item in prefs.GridColumns)
            {
                if (item != null && string.Equals(item.Grid, grid, StringComparison.OrdinalIgnoreCase))
                    result.Add(item.Copy());
            }
            return result;
        }

        /// <summary>Sostituisce le larghezze colonne persistite per lo schema di colonne indicato.</summary>
        public void SaveGridColumns(string grid, IEnumerable<GridColumnLayout> columns)
        {
            if (string.IsNullOrWhiteSpace(grid)) return;
            var prefs = Current.Clone();
            var kept = new List<GridColumnLayout>();
            if (prefs.GridColumns != null)
            {
                foreach (var item in prefs.GridColumns)
                {
                    if (item == null) continue;
                    if (string.Equals(item.Grid, grid, StringComparison.OrdinalIgnoreCase)) continue;
                    kept.Add(item);
                }
            }
            if (columns != null)
            {
                foreach (var item in columns)
                {
                    if (item == null) continue;
                    var copy = item.Copy();
                    copy.Grid = grid;
                    kept.Add(copy);
                }
            }
            prefs.GridColumns = kept;
            Save(prefs);
        }

        public static AppPreferences Normalize(AppPreferences prefs)
        {
            if (prefs == null) return AppPreferences.CreateDefault();
            prefs.DefaultConfiguration = prefs.DefaultConfiguration ?? "";
            prefs.AiProviderType = prefs.AiProviderType ?? "";
            prefs.AiBaseUrl = prefs.AiBaseUrl ?? "";
            prefs.AiModelId = prefs.AiModelId ?? "";
            prefs.AiApiKey = prefs.AiApiKey ?? "";
            prefs.DeepSeekApiKey = prefs.DeepSeekApiKey ?? "";
            prefs.MigraAiLegacySeServe();
            if (prefs.AiMaxTokens < 1024) prefs.AiMaxTokens = 8192;
            if (prefs.AiMaxTokens > 16384) prefs.AiMaxTokens = 16384;
            if (prefs.AiTimeoutSeconds < 30) prefs.AiTimeoutSeconds = 180;
            if (prefs.AiTimeoutSeconds > 600) prefs.AiTimeoutSeconds = 600;
            if (prefs.AiTemperature < 0f || prefs.AiTemperature > 1f) prefs.AiTemperature = 0.2f;
            prefs.DeepSeekApiKey = prefs.AiApiKey ?? "";
            prefs.DeepSeekMaxTokens = prefs.AiMaxTokens;
            prefs.GitPersonalAccessToken = prefs.GitPersonalAccessToken ?? "";
            prefs.FtpTempSuffix = OrDefault(prefs.FtpTempSuffix, AppPreferences.DefaultFtpTempSuffix);
            prefs.FtpOldSuffix = OrDefault(prefs.FtpOldSuffix, AppPreferences.DefaultFtpOldSuffix);
            if (prefs.FtpMaxUploadAttempts <= 0) prefs.FtpMaxUploadAttempts = AppPreferences.DefaultFtpMaxUploadAttempts;
            if (prefs.FtpRetrySleepMs < 0) prefs.FtpRetrySleepMs = AppPreferences.DefaultFtpRetrySleepMs;
            if (prefs.FtpConnectTimeoutMs <= 0) prefs.FtpConnectTimeoutMs = AppPreferences.DefaultFtpConnectTimeoutMs;
            if (prefs.FtpReadTimeoutMs <= 0) prefs.FtpReadTimeoutMs = AppPreferences.DefaultFtpReadTimeoutMs;
            if (prefs.FtpDataConnectTimeoutMs <= 0) prefs.FtpDataConnectTimeoutMs = AppPreferences.DefaultFtpDataConnectTimeoutMs;
            if (prefs.FtpRetryAttempts < 0) prefs.FtpRetryAttempts = AppPreferences.DefaultFtpRetryAttempts;
            prefs.GitExePath = prefs.GitExePath ?? "";
            prefs.NodeExePath = prefs.NodeExePath ?? "";
            prefs.GitScriptInit = OrDefault(prefs.GitScriptInit, AppPreferences.DefaultGitScriptInit);
            prefs.GitScriptUpdate = OrDefault(prefs.GitScriptUpdate, AppPreferences.DefaultGitScriptUpdate);
            prefs.GitScriptStatus = OrDefault(prefs.GitScriptStatus, AppPreferences.DefaultGitScriptStatus);
            prefs.GitScriptTransfer = OrDefault(prefs.GitScriptTransfer, AppPreferences.DefaultGitScriptTransfer);
            prefs.TemaInterfaccia = prefs.TemaInterfaccia ?? "";
            prefs.LastSolutionName = prefs.LastSolutionName ?? "";
            prefs.LastSolutionPath = prefs.LastSolutionPath ?? "";
            if (prefs.MainSplitLogWidth < 0) prefs.MainSplitLogWidth = 0;
            if (prefs.GridColumns == null)
                prefs.GridColumns = new List<GridColumnLayout>();
            return prefs;
        }

        private static string OrDefault(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value;
        }
    }
}
