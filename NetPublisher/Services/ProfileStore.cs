using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NetPublisher.Models;
using NetPublisher.Services.Json;
using SoftStoreHelper.Publishing;

namespace NetPublisher.Services
{
    /// <summary>Carica e salva i profili NetPublisher mantenendo compatibili le configurazioni precedenti.</summary>
    public class ProfileStore
    {
        public ProfileStore()
        {
            NetPublisherDb.EnsureOpened();
        }

        public static string GetExecutableDirectory()
        {
            var location = Assembly.GetExecutingAssembly().Location;
            if (!string.IsNullOrWhiteSpace(location))
            {
                var dir = Path.GetDirectoryName(location);
                if (!string.IsNullOrWhiteSpace(dir))
                    return dir;
            }
            return AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        /// <summary>Cartella dati (exe) dove risiede NetPublisher.db.</summary>
        public string StoreDirectory => NetPublisherDb.Instance.DataDirectory;

        public string DatabasePath => NetPublisherDb.Instance.DatabasePath;

        public void EnsureStore()
        {
            NetPublisherDb.EnsureOpened();
        }

        /// <summary>Descrittore logico profilo (non più path file JSON).</summary>
        public string GetProfilePath(string solutionName)
        {
            var name = string.IsNullOrWhiteSpace(solutionName) ? "?" : solutionName.Trim();
            return DatabasePath + " # " + name;
        }

        public SolutionProfile LoadOrCreate(string solutionPath)
        {
            SolutionScanner.EnsureSolutionFile(solutionPath);
            var name = SolutionScanner.GetSolutionName(solutionPath);
            var existing = LoadByName(name);
            if (existing != null)
            {
                existing.SolutionPath = solutionPath;
                existing.SolutionName = name;
                existing.LastUsed = DateTime.UtcNow.ToString("o");
                existing.IsActive = true;
                Save(existing);
                return existing;
            }
            ProfileQuotaGuard.EnsureCanCreate(this);
            var created = SolutionProfile.CreateDefault(name, solutionPath);
            if (string.IsNullOrWhiteSpace(created.Git.RepositoryPath))
                created.Git.RepositoryPath = GitPublishService.SuggestRepositoryPath(solutionPath);
            Save(created);
            return created;
        }

        public SolutionProfile LoadByName(string solutionName)
        {
            if (string.IsNullOrWhiteSpace(solutionName)) return null;
            EnsureStore();
            using (var cmd = NetPublisherDb.Instance.CreateCommand())
            {
                cmd.CommandText = "SELECT Json FROM Profiles WHERE Name = $n LIMIT 1;";
                cmd.Parameters.AddWithValue("$n", solutionName.Trim());
                var scalar = cmd.ExecuteScalar();
                if (scalar == null || scalar == DBNull.Value) return null;
                return NormalizeFromJson(Convert.ToString(scalar), solutionName);
            }
        }

        /// <summary>Compat: se path è file legacy lo legge; altrimenti interpreta come nome profilo.</summary>
        public SolutionProfile LoadFromFile(string profilePathOrName)
        {
            if (string.IsNullOrWhiteSpace(profilePathOrName))
                throw new ArgumentException("Percorso/nome profilo vuoto.", nameof(profilePathOrName));
            if (File.Exists(profilePathOrName))
            {
                var json = File.ReadAllText(profilePathOrName);
                return NormalizeFromJson(json, profilePathOrName);
            }
            var name = profilePathOrName;
            var hash = profilePathOrName.LastIndexOf(" # ", StringComparison.Ordinal);
            if (hash >= 0)
                name = profilePathOrName.Substring(hash + 3).Trim();
            var loaded = LoadByName(name);
            if (loaded == null)
                throw new FileNotFoundException("Profilo non trovato nel database.", profilePathOrName);
            return loaded;
        }

        /// <summary>Legge il profilo e aggiorna in memoria le impostazioni dei formati precedenti.</summary>
        public static SolutionProfile NormalizeFromJson(string json, string sourceHint)
        {
            if (string.IsNullOrWhiteSpace(json))
                throw new InvalidOperationException("Profilo JSON vuoto: " + sourceHint);
            if (json.IndexOf("\"FtpZip\"", StringComparison.Ordinal) < 0 &&
                json.IndexOf("\"Ftp2\"", StringComparison.Ordinal) >= 0)
            {
                json = json.Replace("\"Ftp2\"", "\"FtpZip\"");
            }
            if (json.IndexOf("VelopackUpdates", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                json = json.Replace("/App_Data/VelopackUpdates/", "/App_Data/ProductUpdate/");
                json = json.Replace("App_Data/VelopackUpdates/", "App_Data/ProductUpdate/");
                json = json.Replace("/App_Data/VelopackUpdates", "/App_Data/ProductUpdate");
            }
            if (json.IndexOf("App_Data/App_Data/ProductPackages", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                json = json.Replace("App_Data/App_Data/ProductPackages", "App_Data/ProductPackages");
            }
            if (json.IndexOf("App_Data/ProductPackages", StringComparison.OrdinalIgnoreCase) < 0
                && json.IndexOf("/ProductPackages", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                json = json.Replace("/ProductPackages/", "/App_Data/ProductPackages/");
                json = json.Replace("/ProductPackages\"", "/App_Data/ProductPackages\"");
            }
            while (json.IndexOf("https:///", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                json = json.Replace("https:///", "https://");
            }
            var profile = NetPublisherJson.Deserialize<SolutionProfile>(json);
            if (profile == null)
                throw new InvalidOperationException("Profilo JSON non valido: " + sourceHint);
            profile.PublishProjectPath = NetPublisherProjectPath.Resolve(profile.SolutionPath, profile.PublishProjectPath);
            if (profile.Ftp == null) profile.Ftp = new FtpConfig { TransferMode = FtpTransferMode.Full };
            if (profile.FtpZip == null) profile.FtpZip = new FtpConfig { TransferMode = FtpTransferMode.Zip };
            if (profile.Git == null) profile.Git = new GitConfig();
            if (profile.DeploymentOrder == null)
                profile.DeploymentOrder = new List<string> { "FTP", "FTPZip", "Git" };
            if (profile.Ftp.ExcludePatterns == null)
                profile.Ftp.ExcludePatterns = new List<string>();
            if (profile.FtpZip.ExcludePatterns == null)
                profile.FtpZip.ExcludePatterns = new List<string>();
            profile.Ftp.TransferMode = FtpTransferMode.Full;
            profile.FtpZip.TransferMode = FtpTransferMode.Zip;
            if (json.IndexOf("\"OnlyChanged\"", StringComparison.Ordinal) < 0)
            {
                profile.Ftp.OnlyChanged = true;
                profile.FtpZip.OnlyChanged = true;
            }
            PublishDirection.EnsureUploadOnly(profile);
            ClearEphemeralFtpState(profile);
            ApplyProductPackagePathMigration(profile);
            SolutionProfile.NormalizeTabVisibility(profile);
            return profile;
        }

        private static void ApplyProductPackagePathMigration(SolutionProfile profile)
        {
            if (profile == null) return;
            if (profile.Ftp != null)
                profile.Ftp.RemotePath = ProductPackagePublishing.MigrateToCanonicalPaths(profile.Ftp.RemotePath);
            if (profile.FtpZip != null)
                profile.FtpZip.RemotePath = ProductPackagePublishing.MigrateToCanonicalPaths(profile.FtpZip.RemotePath);
        }

        public void Save(SolutionProfile profile)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            EnsureStore();
            ClearEphemeralFtpState(profile);
            SolutionProfile.NormalizeTabVisibility(profile);
            profile.LastUsed = DateTime.UtcNow.ToString("o");
            UpsertRaw(NetPublisherDb.Instance, profile);
        }

        internal static void UpsertRaw(NetPublisherDb db, SolutionProfile profile)
        {
            if (db == null) throw new ArgumentNullException(nameof(db));
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            ClearEphemeralFtpState(profile);
            SolutionProfile.NormalizeTabVisibility(profile);
            if (string.IsNullOrWhiteSpace(profile.SolutionName))
                throw new InvalidOperationException("Nome profilo obbligatorio.");
            if (string.IsNullOrWhiteSpace(profile.ProfileId))
                profile.ProfileId = Guid.NewGuid().ToString();
            var name = profile.SolutionName.Trim();
            var json = NetPublisherJson.Serialize(profile);
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = @"
INSERT INTO Profiles(Name, ProfileId, SolutionPath, LastUsed, Json)
VALUES($n, $id, $path, $used, $json)
ON CONFLICT(Name) DO UPDATE SET
  ProfileId = excluded.ProfileId,
  SolutionPath = excluded.SolutionPath,
  LastUsed = excluded.LastUsed,
  Json = excluded.Json;";
                cmd.Parameters.AddWithValue("$n", name);
                cmd.Parameters.AddWithValue("$id", profile.ProfileId ?? "");
                cmd.Parameters.AddWithValue("$path", profile.SolutionPath ?? "");
                cmd.Parameters.AddWithValue("$used", profile.LastUsed ?? "");
                cmd.Parameters.AddWithValue("$json", json);
                cmd.ExecuteNonQuery();
            }
        }

        public bool Exists(string solutionName)
        {
            if (string.IsNullOrWhiteSpace(solutionName)) return false;
            EnsureStore();
            using (var cmd = NetPublisherDb.Instance.CreateCommand())
            {
                cmd.CommandText = "SELECT 1 FROM Profiles WHERE Name = $n LIMIT 1;";
                cmd.Parameters.AddWithValue("$n", solutionName.Trim());
                return cmd.ExecuteScalar() != null;
            }
        }

        public bool Delete(string solutionName)
        {
            if (string.IsNullOrWhiteSpace(solutionName)) return false;
            EnsureStore();
            var name = solutionName.Trim();
            using (var tx = NetPublisherDb.Instance.BeginTransaction())
            {
                int deleted;
                using (var cmd = NetPublisherDb.Instance.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "DELETE FROM Snapshots WHERE ProfileName = $n;";
                    cmd.Parameters.AddWithValue("$n", name);
                    cmd.ExecuteNonQuery();
                }
                using (var cmd = NetPublisherDb.Instance.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = "DELETE FROM Profiles WHERE Name = $n;";
                    cmd.Parameters.AddWithValue("$n", name);
                    deleted = cmd.ExecuteNonQuery();
                }
                tx.Commit();
                return deleted > 0;
            }
        }

        public IList<SolutionProfile> ListProfiles()
        {
            EnsureStore();
            var list = new List<SolutionProfile>();
            using (var cmd = NetPublisherDb.Instance.CreateCommand())
            {
                cmd.CommandText = "SELECT Name, Json FROM Profiles ORDER BY LastUsed DESC;";
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        try
                        {
                            var name = reader.GetString(0);
                            var json = reader.GetString(1);
                            var profile = NormalizeFromJson(json, name);
                            if (string.IsNullOrWhiteSpace(profile.SolutionName))
                                profile.SolutionName = name;
                            list.Add(profile);
                        }
                        catch { /* ignora righe corrotte */ }
                    }
                }
            }
            return list;
        }

        private static void ClearEphemeralFtpState(SolutionProfile profile)
        {
            if (profile == null) return;
            if (profile.Ftp != null) profile.Ftp.CleanHosting = false;
            if (profile.FtpZip != null) profile.FtpZip.CleanHosting = false;
        }
    }
}
