using System;
using System.Collections.Generic;
using System.Linq;
using NetPublisher.Models;
using NetPublisher.Services.Json;

namespace NetPublisher.Services
{
    public sealed class GitConnectionStore
    {
        public GitConnectionStore()
        {
            NetPublisherDb.EnsureOpened();
        }

        public string FilePath => NetPublisherDb.Instance.DatabasePath;

        public static GitConnectionStore Instance { get; private set; }

        public static void SetInstance(GitConnectionStore store)
        {
            Instance = store;
        }

        public List<GitConnection> List()
        {
            return Load().OrderBy(c => c.Name ?? "", StringComparer.OrdinalIgnoreCase).ToList();
        }

        public GitConnection Get(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            return Load().FirstOrDefault(c =>
                string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        public GitConnection Upsert(GitConnection connection)
        {
            if (connection == null) throw new ArgumentNullException(nameof(connection));
            if (string.IsNullOrWhiteSpace(connection.Id))
                connection.Id = Guid.NewGuid().ToString("N");
            if (string.IsNullOrWhiteSpace(connection.Name))
                connection.Name = string.IsNullOrWhiteSpace(connection.Username) ? connection.Id : connection.Username;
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

        public string ResolvePersonalAccessToken(string connectionId)
        {
            if (string.IsNullOrWhiteSpace(connectionId)) return "";
            var conn = Get(connectionId);
            return conn != null ? (conn.PersonalAccessToken ?? "").Trim() : "";
        }

        private List<GitConnection> Load()
        {
            try
            {
                NetPublisherDb.EnsureOpened();
                using (var cmd = NetPublisherDb.Instance.CreateCommand())
                {
                    cmd.CommandText = "SELECT Json FROM GitConnections WHERE Id = 1 LIMIT 1;";
                    var scalar = cmd.ExecuteScalar();
                    if (scalar == null || scalar == DBNull.Value) return new List<GitConnection>();
                    var list = NetPublisherJson.Deserialize<List<GitConnection>>(Convert.ToString(scalar));
                    if (list == null) return new List<GitConnection>();
                    foreach (var c in list)
                    {
                        if (c == null) continue;
                        if (string.IsNullOrWhiteSpace(c.Id)) c.Id = Guid.NewGuid().ToString("N");
                    }
                    return list.Where(c => c != null).ToList();
                }
            }
            catch
            {
                return new List<GitConnection>();
            }
        }

        private void Save(List<GitConnection> list)
        {
            UpsertRaw(NetPublisherDb.Instance, NetPublisherJson.Serialize(list ?? new List<GitConnection>()));
        }

        internal static void UpsertRaw(NetPublisherDb db, string json)
        {
            if (db == null) throw new ArgumentNullException(nameof(db));
            if (string.IsNullOrWhiteSpace(json)) json = "[]";
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = @"
INSERT INTO GitConnections(Id, Json) VALUES(1, $j)
ON CONFLICT(Id) DO UPDATE SET Json = excluded.Json;";
                cmd.Parameters.AddWithValue("$j", json);
                cmd.ExecuteNonQuery();
            }
        }
    }
}
