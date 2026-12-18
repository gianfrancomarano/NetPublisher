using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NetPublisher.Services.Json;

namespace NetPublisher.Services
{
    public sealed class TransferSnapshotStore
    {
        public const string UtcFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

        public TransferSnapshotStore()
        {
            NetPublisherDb.EnsureOpened();
        }

        public static string FormatUtc(DateTime value)
        {
            var utc = value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();
            return utc.ToString(UtcFormat, CultureInfo.InvariantCulture);
        }

        public static bool TryParseUtc(string text, out DateTime utc)
        {
            utc = default(DateTime);
            if (string.IsNullOrWhiteSpace(text)) return false;
            DateTime parsed;
            if (!DateTime.TryParseExact(
                    text.Trim(),
                    UtcFormat,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out parsed))
                return false;
            utc = DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
            return true;
        }

        public TransferSnapshot Load(string profileKey)
        {
            if (string.IsNullOrWhiteSpace(profileKey)) return null;
            NetPublisherDb.EnsureOpened();
            using (var cmd = NetPublisherDb.Instance.CreateCommand())
            {
                cmd.CommandText = "SELECT Json FROM Snapshots WHERE Key = $k LIMIT 1;";
                cmd.Parameters.AddWithValue("$k", profileKey.Trim());
                var scalar = cmd.ExecuteScalar();
                if (scalar == null || scalar == DBNull.Value) return null;
                try
                {
                    var snapshot = NetPublisherJson.DeserializeSnapshot<TransferSnapshot>(Convert.ToString(scalar));
                    if (snapshot == null) return null;
                    NormalizeSnapshot(snapshot, profileKey);
                    return snapshot;
                }
                catch
                {
                    return null;
                }
            }
        }

        public void Save(string profileKey, TransferSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (string.IsNullOrWhiteSpace(profileKey))
                throw new ArgumentException("Chiave snapshot vuota.", nameof(profileKey));
            NetPublisherDb.EnsureOpened();
            NormalizeSnapshot(snapshot, profileKey);
            snapshot.generatedUtc = FormatUtc(DateTime.UtcNow);
            string profileName;
            string tabItemId;
            string label;
            ParseKey(profileKey, out profileName, out tabItemId, out label);
            UpsertRaw(NetPublisherDb.Instance, profileKey.Trim(), profileName, tabItemId, label, snapshot);
        }

        public void Delete(string profileKey)
        {
            if (string.IsNullOrWhiteSpace(profileKey)) return;
            NetPublisherDb.EnsureOpened();
            using (var cmd = NetPublisherDb.Instance.CreateCommand())
            {
                cmd.CommandText = "DELETE FROM Snapshots WHERE Key = $k;";
                cmd.Parameters.AddWithValue("$k", profileKey.Trim());
                cmd.ExecuteNonQuery();
            }
        }

        public int DeleteByProfile(string profileName)
        {
            if (string.IsNullOrWhiteSpace(profileName)) return 0;
            NetPublisherDb.EnsureOpened();
            using (var cmd = NetPublisherDb.Instance.CreateCommand())
            {
                cmd.CommandText = "DELETE FROM Snapshots WHERE ProfileName = $n;";
                cmd.Parameters.AddWithValue("$n", profileName.Trim());
                return cmd.ExecuteNonQuery();
            }
        }

        /// <summary>Copia tutti gli snapshot di un profilo verso un nuovo nome (Salva come).</summary>
        public void CopyProfileSnapshots(string fromProfileName, string toProfileName)
        {
            if (string.IsNullOrWhiteSpace(fromProfileName) || string.IsNullOrWhiteSpace(toProfileName)) return;
            if (string.Equals(fromProfileName, toProfileName, StringComparison.OrdinalIgnoreCase)) return;
            NetPublisherDb.EnsureOpened();
            var from = fromProfileName.Trim();
            var to = toProfileName.Trim();
            var rows = new List<Tuple<string, string, string, string>>();
            using (var sel = NetPublisherDb.Instance.CreateCommand())
            {
                sel.CommandText = "SELECT TabItemId, Label, GeneratedUtc, Json FROM Snapshots WHERE ProfileName = $from;";
                sel.Parameters.AddWithValue("$from", from);
                using (var reader = sel.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        rows.Add(Tuple.Create(
                            reader.GetString(0),
                            reader.IsDBNull(1) ? "" : reader.GetString(1),
                            reader.IsDBNull(2) ? "" : reader.GetString(2),
                            reader.GetString(3)));
                    }
                }
            }
            using (var tx = NetPublisherDb.Instance.BeginTransaction())
            {
                using (var del = NetPublisherDb.Instance.CreateCommand())
                {
                    del.Transaction = tx;
                    del.CommandText = "DELETE FROM Snapshots WHERE ProfileName = $to;";
                    del.Parameters.AddWithValue("$to", to);
                    del.ExecuteNonQuery();
                }
                foreach (var row in rows)
                {
                    var newKey = NetPublisherDb.BuildSnapshotKey(to, row.Item1, row.Item2);
                    using (var ins = NetPublisherDb.Instance.CreateCommand())
                    {
                        ins.Transaction = tx;
                        ins.CommandText = @"
INSERT INTO Snapshots(Key, ProfileName, TabItemId, Label, GeneratedUtc, Json)
VALUES($k, $p, $t, $l, $g, $j);";
                        ins.Parameters.AddWithValue("$k", newKey);
                        ins.Parameters.AddWithValue("$p", to);
                        ins.Parameters.AddWithValue("$t", row.Item1 ?? NetPublisherDb.TabFtp);
                        ins.Parameters.AddWithValue("$l", row.Item2 ?? "");
                        ins.Parameters.AddWithValue("$g", row.Item3 ?? "");
                        ins.Parameters.AddWithValue("$j", row.Item4 ?? "{}");
                        ins.ExecuteNonQuery();
                    }
                }
                tx.Commit();
            }
        }

        internal static void UpsertRaw(
            NetPublisherDb db,
            string key,
            string profileName,
            string tabItemId,
            string label,
            TransferSnapshot snapshot)
        {
            if (db == null) throw new ArgumentNullException(nameof(db));
            NormalizeSnapshot(snapshot, key);
            if (string.IsNullOrWhiteSpace(snapshot.generatedUtc))
                snapshot.generatedUtc = FormatUtc(DateTime.UtcNow);
            var json = NetPublisherJson.SerializeSnapshot(snapshot);
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = @"
INSERT INTO Snapshots(Key, ProfileName, TabItemId, Label, GeneratedUtc, Json)
VALUES($k, $p, $t, $l, $g, $j)
ON CONFLICT(Key) DO UPDATE SET
  ProfileName = excluded.ProfileName,
  TabItemId = excluded.TabItemId,
  Label = excluded.Label,
  GeneratedUtc = excluded.GeneratedUtc,
  Json = excluded.Json;";
                cmd.Parameters.AddWithValue("$k", key);
                cmd.Parameters.AddWithValue("$p", string.IsNullOrWhiteSpace(profileName) ? "default" : profileName.Trim());
                cmd.Parameters.AddWithValue("$t", string.IsNullOrWhiteSpace(tabItemId) ? NetPublisherDb.TabFtp : tabItemId.Trim());
                cmd.Parameters.AddWithValue("$l", label ?? "");
                cmd.Parameters.AddWithValue("$g", snapshot.generatedUtc ?? "");
                cmd.Parameters.AddWithValue("$j", json);
                cmd.ExecuteNonQuery();
            }
        }

        private static void ParseKey(string profileKey, out string profileName, out string tabItemId, out string label)
        {
            profileName = "default";
            tabItemId = NetPublisherDb.TabFtp;
            label = "";
            if (string.IsNullOrWhiteSpace(profileKey)) return;
            var key = profileKey.Trim();
            var tabFtp = "_" + NetPublisherDb.TabFtp + "_";
            var tabZip = "_" + NetPublisherDb.TabFtpZip + "_";
            var idxFtp = key.IndexOf(tabFtp, StringComparison.OrdinalIgnoreCase);
            var idxZip = key.IndexOf(tabZip, StringComparison.OrdinalIgnoreCase);
            if (idxZip >= 0 && (idxFtp < 0 || idxZip < idxFtp))
            {
                profileName = key.Substring(0, idxZip);
                tabItemId = NetPublisherDb.TabFtpZip;
                label = key.Substring(idxZip + tabZip.Length);
                return;
            }
            if (idxFtp >= 0)
            {
                profileName = key.Substring(0, idxFtp);
                tabItemId = NetPublisherDb.TabFtp;
                label = key.Substring(idxFtp + tabFtp.Length);
            }
            else
            {
                profileName = key;
            }
        }

        private static void NormalizeSnapshot(TransferSnapshot snapshot, string profileKey)
        {
            if (snapshot == null) return;
            if (string.IsNullOrWhiteSpace(snapshot.profile))
                snapshot.profile = string.IsNullOrWhiteSpace(profileKey) ? "default" : profileKey.Trim();
            if (snapshot.files == null)
                snapshot.files = new List<TransferSnapshotFile>();
        }
    }

    public sealed class TransferSnapshot
    {
        public string profile { get; set; }
        public string generatedUtc { get; set; }
        public List<TransferSnapshotFile> files { get; set; } = new List<TransferSnapshotFile>();

        public Dictionary<string, TransferSnapshotFile> ToMap()
        {
            return files
                .Where(f => f != null && !string.IsNullOrWhiteSpace(f.relativename))
                .GroupBy(f => f.relativename, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Last(), StringComparer.OrdinalIgnoreCase);
        }
    }

    public sealed class TransferSnapshotFile
    {
        public string relativename { get; set; }
        public long sizeBytes { get; set; }
        public string lastWriteUtc { get; set; }
    }
}
