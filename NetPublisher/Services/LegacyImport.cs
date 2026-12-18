using System;
using System.IO;
using System.Text;
using NetPublisher.Services.Json;

namespace NetPublisher.Services
{
    /// <summary>Import one-shot da cartelle/file legacy verso NetPublisher.db, poi elimina i file.</summary>
    public static class LegacyImport
    {
        public static void Run(NetPublisherDb db)
        {
            if (db == null) throw new ArgumentNullException(nameof(db));
            var exe = ProfileStore.GetExecutableDirectory();
            var log = new StringBuilder();
            try
            {
                ImportProfiles(db, exe, log);
                ImportSnapshots(db, exe, log);
                ImportPreferences(db, exe, log);
                ImportFtpConnections(db, exe, log);
                ImportGitConnections(db, exe, log);
                PurgeLegacy(exe, log);
                db.SetMeta("LegacyImportDone", DateTime.UtcNow.ToString("o"));
                db.SetMeta("LegacyImportLog", log.ToString());
            }
            catch (Exception ex)
            {
                db.SetMeta("LegacyImportError", ex.Message ?? "");
                throw;
            }
        }

        /// <summary>Se resta Profiles accanto all'exe, importa i JSON assenti e elimina la cartella.</summary>
        public static void RemoveLeftoverProfilesFolder(NetPublisherDb db)
        {
            if (db == null) return;
            var exe = ProfileStore.GetExecutableDirectory();
            var dir = Path.Combine(exe, "Profiles");
            if (!Directory.Exists(dir)) return;
            var log = new StringBuilder();
            try
            {
                ImportJsonProfilesFromDirectory(db, dir, log, skipExisting: true);
                if (!HasFtpConnections(db))
                {
                    if (!TryImportFtpConnectionsFile(db, Path.Combine(dir, "serverftp.cfg"), log)
                        && !TryImportFtpConnectionsFile(db, Path.Combine(dir, "profiles.cfg"), log))
                        TryImportFtpConnectionsFile(db, Path.Combine(dir, "_connections.json"), log);
                }
                TryDeleteDirectory(dir, log);
                db.SetMeta("ProfilesFolderRemoved", DateTime.UtcNow.ToString("o"));
                db.SetMeta("ProfilesFolderRemovedLog", log.ToString());
            }
            catch (Exception ex)
            {
                db.SetMeta("ProfilesFolderRemovedError", ex.Message ?? "");
            }
        }

        private static void ImportProfiles(NetPublisherDb db, string exe, StringBuilder log)
        {
            ImportJsonProfilesFromDirectory(db, Path.Combine(exe, "Profiles"), log, skipExisting: false);
            ImportJsonProfilesFromDirectory(db, Path.Combine(exe, "statusline"), log, skipExisting: false);
        }

        private static void ImportJsonProfilesFromDirectory(NetPublisherDb db, string dir, StringBuilder log, bool skipExisting)
        {
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.GetFiles(dir, "*.json"))
            {
                var name = Path.GetFileName(file);
                if (name.StartsWith("_", StringComparison.Ordinal)) continue;
                try
                {
                    var json = File.ReadAllText(file);
                    var profile = ProfileStore.NormalizeFromJson(json, file);
                    if (profile == null || string.IsNullOrWhiteSpace(profile.SolutionName))
                    {
                        if (profile != null)
                            profile.SolutionName = Path.GetFileNameWithoutExtension(file);
                    }
                    if (profile == null || string.IsNullOrWhiteSpace(profile.SolutionName))
                    {
                        log.AppendLine("Profilo saltato: " + file);
                        continue;
                    }
                    if (skipExisting && ProfileNameExists(db, profile.SolutionName))
                    {
                        log.AppendLine("Profilo già in DB: " + profile.SolutionName);
                        continue;
                    }
                    ProfileStore.UpsertRaw(db, profile);
                    log.AppendLine("Profilo importato: " + profile.SolutionName);
                }
                catch (Exception ex)
                {
                    log.AppendLine("Profilo errore " + file + ": " + ex.Message);
                }
            }
        }

        private static bool ProfileNameExists(NetPublisherDb db, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "SELECT 1 FROM Profiles WHERE Name = $n LIMIT 1;";
                cmd.Parameters.AddWithValue("$n", name.Trim());
                return cmd.ExecuteScalar() != null;
            }
        }

        private static bool HasFtpConnections(NetPublisherDb db)
        {
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = "SELECT Json FROM FtpConnections WHERE Id = 1 LIMIT 1;";
                var v = cmd.ExecuteScalar();
                if (v == null || v == DBNull.Value) return false;
                var json = Convert.ToString(v);
                return !string.IsNullOrWhiteSpace(json) && json.Trim() != "[]";
            }
        }

        private static bool TryImportFtpConnectionsFile(NetPublisherDb db, string path, StringBuilder log)
        {
            if (!File.Exists(path)) return false;
            try
            {
                ConnectionStore.UpsertRaw(db, File.ReadAllText(path));
                log.AppendLine("FTP connections importate: " + Path.GetFileName(path));
                return true;
            }
            catch (Exception ex)
            {
                log.AppendLine("FTP connections errore " + path + ": " + ex.Message);
                return false;
            }
        }

        private static void ImportSnapshots(NetPublisherDb db, string exe, StringBuilder log)
        {
            var dir = Path.Combine(exe, "Snapshots");
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.GetFiles(dir, "*.dat"))
            {
                try
                {
                    var rawKey = Path.GetFileNameWithoutExtension(file);
                    string profileName;
                    string tabItemId;
                    string label;
                    if (!TryMapLegacySnapshotKey(rawKey, out profileName, out tabItemId, out label))
                    {
                        log.AppendLine("Snapshot chiave non mappata: " + rawKey);
                        continue;
                    }
                    var json = File.ReadAllText(file);
                    var snapshot = NetPublisherJson.DeserializeSnapshot<TransferSnapshot>(json);
                    if (snapshot == null) continue;
                    var key = NetPublisherDb.BuildSnapshotKey(profileName, tabItemId, label);
                    TransferSnapshotStore.UpsertRaw(db, key, profileName, tabItemId, label, snapshot);
                    log.AppendLine("Snapshot importato: " + rawKey + " → " + key);
                }
                catch (Exception ex)
                {
                    log.AppendLine("Snapshot errore " + file + ": " + ex.Message);
                }
            }
        }

        internal static bool TryMapLegacySnapshotKey(string rawKey, out string profileName, out string tabItemId, out string label)
        {
            profileName = null;
            tabItemId = NetPublisherDb.TabFtp;
            label = "";
            if (string.IsNullOrWhiteSpace(rawKey)) return false;
            var key = rawKey.Trim();
            var sep = key.IndexOf("__", StringComparison.Ordinal);
            if (sep <= 0)
            {
                // Già nuovo formato? Profile_tabFtp_Label
                if (key.IndexOf("_" + NetPublisherDb.TabFtp + "_", StringComparison.OrdinalIgnoreCase) >= 0
                    || key.IndexOf("_" + NetPublisherDb.TabFtpZip + "_", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var parts = key.Split(new[] { '_' }, 3);
                    if (parts.Length >= 3)
                    {
                        profileName = parts[0];
                        tabItemId = parts[1];
                        label = parts[2];
                        return true;
                    }
                }
                profileName = key;
                return true;
            }
            profileName = key.Substring(0, sep);
            var rest = key.Substring(sep + 2);
            string mode;
            var us = rest.IndexOf('_');
            if (us < 0)
            {
                mode = rest;
                label = "";
            }
            else
            {
                mode = rest.Substring(0, us);
                label = rest.Substring(us + 1);
            }
            tabItemId = string.Equals(mode, "zip", StringComparison.OrdinalIgnoreCase)
                ? NetPublisherDb.TabFtpZip
                : NetPublisherDb.TabFtp;
            return !string.IsNullOrWhiteSpace(profileName);
        }

        private static void ImportPreferences(NetPublisherDb db, string exe, StringBuilder log)
        {
            var path = Path.Combine(exe, "preferences.config");
            if (!File.Exists(path)) return;
            try
            {
                var json = File.ReadAllText(path);
                PreferencesStore.UpsertRaw(db, json);
                log.AppendLine("Preferenze importate: preferences.config");
            }
            catch (Exception ex)
            {
                log.AppendLine("Preferenze errore: " + ex.Message);
            }
        }

        private static void ImportFtpConnections(NetPublisherDb db, string exe, StringBuilder log)
        {
            var candidates = new[]
            {
                Path.Combine(exe, "serverftp.cfg"),
                Path.Combine(exe, "Profiles", "serverftp.cfg"),
                Path.Combine(exe, "Profiles", "profiles.cfg"),
                Path.Combine(exe, "Profiles", "_connections.json")
            };
            foreach (var path in candidates)
            {
                if (!File.Exists(path)) continue;
                try
                {
                    var json = File.ReadAllText(path);
                    ConnectionStore.UpsertRaw(db, json);
                    log.AppendLine("FTP connections importate: " + Path.GetFileName(path));
                    return;
                }
                catch (Exception ex)
                {
                    log.AppendLine("FTP connections errore " + path + ": " + ex.Message);
                }
            }
        }

        private static void ImportGitConnections(NetPublisherDb db, string exe, StringBuilder log)
        {
            var path = Path.Combine(exe, "servergit.cfg");
            if (!File.Exists(path)) return;
            try
            {
                var json = File.ReadAllText(path);
                GitConnectionStore.UpsertRaw(db, json);
                log.AppendLine("Git connections importate: servergit.cfg");
            }
            catch (Exception ex)
            {
                log.AppendLine("Git connections errore: " + ex.Message);
            }
        }

        private static void PurgeLegacy(string exe, StringBuilder log)
        {
            TryDeleteDirectory(Path.Combine(exe, "Profiles"), log);
            TryDeleteDirectory(Path.Combine(exe, "Snapshots"), log);
            TryDeleteDirectory(Path.Combine(exe, "statusline"), log);
            TryDeleteFile(Path.Combine(exe, "preferences.config"), log);
            TryDeleteFile(Path.Combine(exe, "serverftp.cfg"), log);
            TryDeleteFile(Path.Combine(exe, "servergit.cfg"), log);
        }

        private static void TryDeleteDirectory(string path, StringBuilder log)
        {
            try
            {
                if (!Directory.Exists(path)) return;
                Directory.Delete(path, true);
                log.AppendLine("Eliminata cartella: " + path);
            }
            catch (Exception ex)
            {
                log.AppendLine("Elimina cartella fallita " + path + ": " + ex.Message);
            }
        }

        private static void TryDeleteFile(string path, StringBuilder log)
        {
            try
            {
                if (!File.Exists(path)) return;
                File.Delete(path);
                log.AppendLine("Eliminato file: " + path);
            }
            catch (Exception ex)
            {
                log.AppendLine("Elimina file fallita " + path + ": " + ex.Message);
            }
        }
    }
}
