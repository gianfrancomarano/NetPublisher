using System;
using System.Collections.Generic;
using System.IO;
using NetPublisher.Models;

namespace NetPublisher.Services
{
    /// <summary>Stato della pubblicazione locale rispetto a quella sul server.</summary>
    public enum PublishStatus
    {
        /// <summary>Nessuna cartella di pubblicazione locale (o vuota): nulla da confrontare.</summary>
        None,
        /// <summary>La cartella locale corrisponde a quanto caricato sul server.</summary>
        UpToDate,
        /// <summary>La cartella locale è più recente di quanto caricato sul server.</summary>
        Outdated,
        /// <summary>Nessun upload registrato: impossibile determinare lo stato.</summary>
        Unknown
    }

    /// <summary>
    /// Memorizza (per profilo) la data massima dei file caricati sul server e verifica se la
    /// cartella di pubblicazione locale è più recente di quanto pubblicato.
    /// Stato persistito nella tabella Meta di NetPublisher.db (nessuna modifica di schema).
    /// </summary>
    public static class PublishFreshnessStore
    {
        private const string KeyPrefix = "PublishMaxUtc:";

        private static string KeyFor(string profileName)
        {
            var name = string.IsNullOrWhiteSpace(profileName) ? "default" : profileName.Trim();
            return KeyPrefix + name;
        }

        /// <summary>Registra la data massima (UTC) dei file locali caricati sul server per il profilo.</summary>
        public static void RememberPublishedMax(string profileName, DateTime localMaxUtc)
        {
            if (string.IsNullOrWhiteSpace(profileName)) return;
            NetPublisherDb.EnsureOpened();
            NetPublisherDb.Instance.SetMeta(KeyFor(profileName), TransferSnapshotStore.FormatUtc(localMaxUtc));
        }

        /// <summary>Data massima (UTC) dei file caricati sul server, oppure null se mai pubblicato.</summary>
        public static DateTime? GetPublishedMax(string profileName)
        {
            if (string.IsNullOrWhiteSpace(profileName)) return null;
            NetPublisherDb.EnsureOpened();
            var raw = NetPublisherDb.Instance.GetMeta(KeyFor(profileName));
            DateTime utc;
            return TransferSnapshotStore.TryParseUtc(raw, out utc) ? utc : (DateTime?)null;
        }

        /// <summary>Rimuove lo stato di pubblicazione memorizzato per il profilo.</summary>
        public static void Clear(string profileName)
        {
            if (string.IsNullOrWhiteSpace(profileName)) return;
            NetPublisherDb.EnsureOpened();
            using (var cmd = NetPublisherDb.Instance.CreateCommand())
            {
                cmd.CommandText = "DELETE FROM Meta WHERE Key = $k;";
                cmd.Parameters.AddWithValue("$k", KeyFor(profileName));
                cmd.ExecuteNonQuery();
            }
        }

        /// <summary>
        /// Data massima (UTC) dei file pubblicabili presenti nella cartella publish (sottocartelle incluse),
        /// rispettando i pattern Escludi. Null se la cartella non esiste o non contiene file.
        /// </summary>
        public static DateTime? GetLocalPublishMaxUtc(string publishDir, IEnumerable<string> excludePatterns)
        {
            if (string.IsNullOrWhiteSpace(publishDir) || !Directory.Exists(publishDir))
                return null;
            var files = PublishFilterService.ListPublishFiles(publishDir, excludePatterns);
            DateTime? max = null;
            foreach (var file in files)
            {
                DateTime lastWrite;
                try { lastWrite = File.GetLastWriteTimeUtc(file); }
                catch { continue; }
                if (max == null || lastWrite > max.Value)
                    max = lastWrite;
            }
            return max;
        }

        /// <summary>
        /// Verifica se la pubblicazione locale è diversa da quella sul server.
        /// Outdated se la cartella locale è più recente dell'ultimo upload;
        /// Unknown se non esiste alcun upload registrato; UpToDate altrimenti.
        /// </summary>
        public static PublishStatus GetStatus(SolutionProfile profile)
        {
            if (profile == null) return PublishStatus.None;
            var publishDir = LocalPublishService.TryGetPublishDirectory(profile);
            var excludes = profile.Ftp != null ? profile.Ftp.ExcludePatterns : null;
            var localMax = GetLocalPublishMaxUtc(publishDir, excludes);
            if (localMax == null) return PublishStatus.None;
            var publishedMax = GetPublishedMax(profile.SolutionName);
            if (publishedMax == null) return PublishStatus.Unknown;
            return localMax.Value > publishedMax.Value ? PublishStatus.Outdated : PublishStatus.UpToDate;
        }
    }
}
