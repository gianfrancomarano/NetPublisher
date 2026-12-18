using System;
using System.Collections.Generic;
using System.Linq;
using NetPublisher.Models;
using NetPublisher.Services.Json;

namespace NetPublisher.Services
{
    public sealed class ConnectionStore
    {
        public ConnectionStore()
        {
            NetPublisherDb.EnsureOpened();
        }

        public string FilePath => NetPublisherDb.Instance.DatabasePath;

        public List<FtpConnection> List()
        {
            return Load().OrderBy(c => c.Name ?? "", StringComparer.OrdinalIgnoreCase).ToList();
        }

        public FtpConnection Get(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            return Load().FirstOrDefault(c =>
                string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        public FtpConnection Upsert(FtpConnection connection)
        {
            if (connection == null) throw new ArgumentNullException(nameof(connection));
            if (string.IsNullOrWhiteSpace(connection.Id))
                connection.Id = Guid.NewGuid().ToString("N");
            if (string.IsNullOrWhiteSpace(connection.Name))
                connection.Name = string.IsNullOrWhiteSpace(connection.Host) ? connection.Id : connection.Host;
            var list = Load();
            var idx = list.FindIndex(c => string.Equals(c.Id, connection.Id, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) list[idx] = connection;
            else list.Add(connection);
            Save(list);
            return connection;
        }

        public bool Delete(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            var list = Load();
            var removed = list.RemoveAll(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
            if (removed == 0) return false;
            Save(list);
            return true;
        }

        public FtpConfig ResolveForUpload(FtpConfig ftp)
        {
            if (ftp == null) throw new ArgumentNullException(nameof(ftp));
            var resolved = CloneFtp(ftp);
            if (string.IsNullOrWhiteSpace(ftp.ConnectionId))
                return resolved;
            var conn = Get(ftp.ConnectionId);
            if (conn == null)
                throw new InvalidOperationException(
                    "Connessione FTP non trovata (Id=" + ftp.ConnectionId + "). Seleziona o salva di nuovo la connessione.");
            conn.ApplyHostSettingsTo(resolved);
            resolved.RemotePath = ftp.RemotePath;
            resolved.LocalPath = ftp.LocalPath;
            resolved.TransferMode = ftp.TransferMode;
            resolved.ZipFileNameTemplate = ftp.ZipFileNameTemplate;
            resolved.OnlyChanged = ftp.OnlyChanged;
            resolved.CleanHosting = conn.CleanHosting;
            if (string.Equals(resolved.TransferMode, FtpTransferMode.Zip, StringComparison.OrdinalIgnoreCase))
                resolved.CleanHosting = false;
            resolved.ExcludePatterns = ftp.ExcludePatterns != null
                ? new List<string>(ftp.ExcludePatterns)
                : new List<string>();
            resolved.Enabled = ftp.Enabled;
            resolved.Direction = ftp.Direction;
            resolved.ConnectionId = ftp.ConnectionId;
            return resolved;
        }

        private List<FtpConnection> Load()
        {
            try
            {
                NetPublisherDb.EnsureOpened();
                using (var cmd = NetPublisherDb.Instance.CreateCommand())
                {
                    cmd.CommandText = "SELECT Json FROM FtpConnections WHERE Id = 1 LIMIT 1;";
                    var scalar = cmd.ExecuteScalar();
                    if (scalar == null || scalar == DBNull.Value) return new List<FtpConnection>();
                    var list = NetPublisherJson.Deserialize<List<FtpConnection>>(Convert.ToString(scalar));
                    if (list == null) return new List<FtpConnection>();
                    foreach (var c in list)
                    {
                        if (c == null) continue;
                        if (string.IsNullOrWhiteSpace(c.Id)) c.Id = Guid.NewGuid().ToString("N");
                        if (c.Port <= 0) c.Port = 21;
                    }
                    return list.Where(c => c != null).ToList();
                }
            }
            catch
            {
                return new List<FtpConnection>();
            }
        }

        private void Save(List<FtpConnection> list)
        {
            UpsertRaw(NetPublisherDb.Instance, NetPublisherJson.Serialize(list ?? new List<FtpConnection>()));
        }

        internal static void UpsertRaw(NetPublisherDb db, string json)
        {
            if (db == null) throw new ArgumentNullException(nameof(db));
            if (string.IsNullOrWhiteSpace(json)) json = "[]";
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = @"
INSERT INTO FtpConnections(Id, Json) VALUES(1, $j)
ON CONFLICT(Id) DO UPDATE SET Json = excluded.Json;";
                cmd.Parameters.AddWithValue("$j", json);
                cmd.ExecuteNonQuery();
            }
        }

        private static FtpConfig CloneFtp(FtpConfig src)
        {
            return new FtpConfig
            {
                Enabled = src.Enabled,
                Host = src.Host ?? "",
                Port = src.Port,
                Username = src.Username ?? "",
                Password = src.Password ?? "",
                RemotePath = src.RemotePath ?? "/",
                LocalPath = src.LocalPath ?? "",
                UseSsl = src.UseSsl,
                UsePassiveMode = src.UsePassiveMode,
                TransferMode = src.TransferMode,
                ZipFileNameTemplate = src.ZipFileNameTemplate,
                OnlyChanged = src.OnlyChanged,
                CleanHosting = src.CleanHosting,
                Direction = src.Direction,
                ExcludePatterns = src.ExcludePatterns != null
                    ? new List<string>(src.ExcludePatterns)
                    : new List<string>(),
                ConnectionId = src.ConnectionId
            };
        }
    }
}
