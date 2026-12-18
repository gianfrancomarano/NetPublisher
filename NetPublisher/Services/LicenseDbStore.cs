using System;
using System.IO;
using SoftStoreHelper;

namespace NetPublisher.Services
{
    /// <summary>Licenza SoftStore in NetPublisher.db; file .key accanto all'exe per <see cref="LicenseKeyFileStore"/> (sealed).</summary>
    public static class LicenseDbStore
    {
        private const string LegacyRuntimeFolderName = ".np-host";

        /// <summary>Cartella exe host: SoftStoreHelper legge/scrive la .key qui (niente sottocartella .np-host).</summary>
        public static string LicenseShadowDirectory => ProfileStore.GetExecutableDirectory();

        public static void SalvaPayload(string codiceApp, string payload, bool eCifrato)
        {
            NetPublisherDb.EnsureOpened();
            var code = (codiceApp ?? "").Trim();
            if (string.IsNullOrEmpty(code) || string.IsNullOrWhiteSpace(payload))
                return;
            using (var cmd = NetPublisherDb.Instance.CreateCommand())
            {
                cmd.CommandText = @"
INSERT INTO License (CodiceApp, Payload, ECifrato, AttivazioneRifiutata, RifiutataUtc, AggiornatoUtc)
VALUES ($c, $p, $e, 0, NULL, $u)
ON CONFLICT(CodiceApp) DO UPDATE SET
  Payload = excluded.Payload,
  ECifrato = excluded.ECifrato,
  AttivazioneRifiutata = 0,
  RifiutataUtc = NULL,
  AggiornatoUtc = excluded.AggiornatoUtc;";
                cmd.Parameters.AddWithValue("$c", code);
                cmd.Parameters.AddWithValue("$p", payload.Trim());
                cmd.Parameters.AddWithValue("$e", eCifrato ? 1 : 0);
                cmd.Parameters.AddWithValue("$u", UtcNow());
                cmd.ExecuteNonQuery();
            }
        }

        public static void SegnaRifiutata(string codiceApp)
        {
            NetPublisherDb.EnsureOpened();
            var code = (codiceApp ?? "").Trim();
            if (string.IsNullOrEmpty(code))
                return;
            using (var cmd = NetPublisherDb.Instance.CreateCommand())
            {
                cmd.CommandText = @"
INSERT INTO License (CodiceApp, Payload, ECifrato, AttivazioneRifiutata, RifiutataUtc, AggiornatoUtc)
VALUES ($c, '', 1, 1, $r, $u)
ON CONFLICT(CodiceApp) DO UPDATE SET
  AttivazioneRifiutata = 1,
  RifiutataUtc = excluded.RifiutataUtc,
  AggiornatoUtc = excluded.AggiornatoUtc;";
                cmd.Parameters.AddWithValue("$c", code);
                cmd.Parameters.AddWithValue("$r", UtcNow());
                cmd.Parameters.AddWithValue("$u", UtcNow());
                cmd.ExecuteNonQuery();
            }
        }

        public static void Cancella(string codiceApp)
        {
            NetPublisherDb.EnsureOpened();
            var code = (codiceApp ?? "").Trim();
            if (string.IsNullOrEmpty(code))
                return;
            using (var cmd = NetPublisherDb.Instance.CreateCommand())
            {
                cmd.CommandText = "DELETE FROM License WHERE CodiceApp = $c;";
                cmd.Parameters.AddWithValue("$c", code);
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>DB → cartella shadow per SoftStoreHelper.</summary>
        public static void MaterializzaShadow(string codiceApp)
        {
            NetPublisherDb.EnsureOpened();
            var code = (codiceApp ?? "").Trim();
            var dir = LicenseShadowDirectory;
            var keyPath = Path.Combine(dir, LicenseKeyFileNames.KeyFileName(code));
            var declinedPath = Path.Combine(dir, LicenseKeyFileNames.DeclinedMarkerFileName(code));
            try
            {
                if (File.Exists(keyPath))
                    File.Delete(keyPath);
                if (File.Exists(declinedPath))
                    File.Delete(declinedPath);
            }
            catch { /* ignore */ }

            using (var cmd = NetPublisherDb.Instance.CreateCommand())
            {
                cmd.CommandText = @"SELECT Payload, ECifrato, AttivazioneRifiutata, RifiutataUtc
FROM License WHERE CodiceApp = $c LIMIT 1;";
                cmd.Parameters.AddWithValue("$c", code);
                using (var r = cmd.ExecuteReader())
                {
                    if (!r.Read())
                        return;
                    var rifiutata = r.GetInt32(2) != 0;
                    var payload = r.IsDBNull(0) ? "" : r.GetString(0);
                    if (rifiutata)
                    {
                        var when = r.IsDBNull(3) ? UtcNow() : r.GetString(3);
                        File.WriteAllText(declinedPath, when);
                        return;
                    }
                    if (!string.IsNullOrWhiteSpace(payload))
                        File.WriteAllText(keyPath, payload.Trim());
                }
            }
        }

        /// <summary>Cartella shadow → DB (dopo UI SoftStore).</summary>
        public static void PersistiDaShadow(string codiceApp)
        {
            NetPublisherDb.EnsureOpened();
            var code = (codiceApp ?? "").Trim();
            var dir = LicenseShadowDirectory;
            var keyPath = Path.Combine(dir, LicenseKeyFileNames.KeyFileName(code));
            var declinedPath = Path.Combine(dir, LicenseKeyFileNames.DeclinedMarkerFileName(code));
            if (File.Exists(keyPath))
            {
                var payload = File.ReadAllText(keyPath).Trim();
                if (payload.Length > 0)
                {
                    SalvaPayload(code, payload, eCifrato: payload.StartsWith("SS1:", StringComparison.Ordinal));
                    return;
                }
            }
            if (File.Exists(declinedPath))
            {
                SegnaRifiutata(code);
                return;
            }
            Cancella(code);
        }

        /// <summary>Una tantum: .key / marker da cartella exe o legacy .np-host\licenza-shadow → DB.</summary>
        public static void MigraDaCartellaExeSeNecessario(string codiceApp)
        {
            NetPublisherDb.EnsureOpened();
            var db = NetPublisherDb.Instance;
            if (!string.IsNullOrWhiteSpace(db.GetMeta("LicenseFilesMigrated")))
            {
                ProvaRimuovereCartellaLegacyNpHost();
                return;
            }
            var code = (codiceApp ?? "").Trim();
            if (string.IsNullOrEmpty(code))
            {
                db.SetMeta("LicenseFilesMigrated", UtcNow());
                ProvaRimuovereCartellaLegacyNpHost();
                return;
            }
            if (HaRiga(code))
            {
                db.SetMeta("LicenseFilesMigrated", UtcNow());
                ProvaRimuovereCartellaLegacyNpHost();
                return;
            }
            var exe = ProfileStore.GetExecutableDirectory();
            var legacyDir = Path.Combine(exe, LegacyRuntimeFolderName, "licenza-shadow");
            var keyPath = PrimoFileEsistente(
                Path.Combine(exe, LicenseKeyFileNames.KeyFileName(code)),
                Path.Combine(legacyDir, LicenseKeyFileNames.KeyFileName(code)));
            var declinedPath = PrimoFileEsistente(
                Path.Combine(exe, LicenseKeyFileNames.DeclinedMarkerFileName(code)),
                Path.Combine(legacyDir, LicenseKeyFileNames.DeclinedMarkerFileName(code)));
            try
            {
                if (keyPath != null)
                {
                    var payload = File.ReadAllText(keyPath).Trim();
                    if (payload.Length > 0)
                        SalvaPayload(code, payload, eCifrato: payload.StartsWith("SS1:", StringComparison.Ordinal));
                }
                else if (declinedPath != null)
                {
                    SegnaRifiutata(code);
                }
                // Non cancellare la .key in exe: resta lo shadow ufficiale per SoftStoreHelper.
                if (keyPath != null && !PathsEqual(keyPath, Path.Combine(exe, LicenseKeyFileNames.KeyFileName(code))))
                    TryDelete(keyPath);
                if (declinedPath != null && !PathsEqual(declinedPath, Path.Combine(exe, LicenseKeyFileNames.DeclinedMarkerFileName(code))))
                    TryDelete(declinedPath);
            }
            catch
            {
                // best-effort; riprova al prossimo avvio se Meta non scritto
                return;
            }
            db.SetMeta("LicenseFilesMigrated", UtcNow());
            ProvaRimuovereCartellaLegacyNpHost();
        }

        private static string PrimoFileEsistente(string a, string b)
        {
            if (File.Exists(a)) return a;
            if (File.Exists(b)) return b;
            return null;
        }

        private static bool PathsEqual(string a, string b)
        {
            try
            {
                return string.Equals(
                    Path.GetFullPath(a ?? ""),
                    Path.GetFullPath(b ?? ""),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        private static void ProvaRimuovereCartellaLegacyNpHost()
        {
            try
            {
                var root = Path.Combine(ProfileStore.GetExecutableDirectory(), LegacyRuntimeFolderName);
                if (!Directory.Exists(root))
                    return;
                var shadow = Path.Combine(root, "licenza-shadow");
                if (Directory.Exists(shadow))
                {
                    foreach (var f in Directory.EnumerateFiles(shadow))
                        TryDelete(f);
                    try { Directory.Delete(shadow, false); } catch { /* ignore */ }
                }
                try { Directory.Delete(root, true); } catch { /* ignore se non vuota */ }
            }
            catch { /* ignore */ }
        }

        private static bool HaRiga(string codiceApp)
        {
            using (var cmd = NetPublisherDb.Instance.CreateCommand())
            {
                cmd.CommandText = "SELECT 1 FROM License WHERE CodiceApp = $c LIMIT 1;";
                cmd.Parameters.AddWithValue("$c", codiceApp);
                return cmd.ExecuteScalar() != null;
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch { /* ignore */ }
        }

        private static string UtcNow() => DateTime.UtcNow.ToString("o");
    }
}
