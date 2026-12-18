using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using FluentFTP;
using FluentFTP.Exceptions;
using NetPublisher.Models;
using NetPublisher.UI;
using FtpProfile = NetPublisher.Models.FtpConfig;

namespace NetPublisher.Services
{
    /// <summary>Trasferimento FTP classico: upload stabile (temp + rename) con snapshot locale.</summary>
    public static class FtpUploadService
    {
        private static AppPreferences Prefs()
        {
            return PreferencesStore.Instance?.Current ?? AppPreferences.CreateDefault();
        }

        public static void UploadFile(
            FtpProfile ftp,
            string localFilePath,
            string remoteFileName,
            ProcessProgress progress,
            Action<string> log,
            int globalStart,
            int globalEnd,
            string operationLabel = null)
        {
            var label = string.IsNullOrWhiteSpace(operationLabel) ? "FTP" : operationLabel;
            if (ftp == null) throw new ArgumentNullException(nameof(ftp));
            if (string.IsNullOrWhiteSpace(localFilePath) || !File.Exists(localFilePath))
                throw new FileNotFoundException("File locale non trovato.", localFilePath);
            Validate(ftp);
            var remoteRoot = NormalizeRemoteRoot(ftp.RemotePath);
            var name = string.IsNullOrWhiteSpace(remoteFileName) ? Path.GetFileName(localFilePath) : remoteFileName;
            var remoteFile = CombineRemote(remoteRoot, name);
            var totalBytes = new FileInfo(localFilePath).Length;
            progress?.BeginTransfer(label + " Zip", 1, globalStart, globalEnd);
            progress?.ReportPhase(globalStart, label + ": connessione a " + ftp.Host + "…");
            using (var client = CreateClient(ftp))
            {
                log?.Invoke(label + ": connessione a " + ftp.Host + ":" + ftp.Port + (ftp.UseSsl ? " (FTPS)" : "") + "…");
                client.Connect();
                progress?.ReportPhase(
                    globalStart + Math.Max(1, (globalEnd - globalStart) / 20),
                    label + ": connesso, preparazione upload…");
                log?.Invoke(label + ": upload " + name + " → " + remoteFile);
                progress?.ReportByteProgress(name, 0, totalBytes);
                UploadStable(client, ftp, localFilePath, remoteFile, name, totalBytes, progress, log);
                progress?.ReportByteProgress(name, totalBytes, totalBytes);
                progress?.ReportFile(name);
                log?.Invoke("✓  " + name);
                client.Disconnect();
            }
            var zipSummary = label + " Zip: caricato " + name + " → " + remoteFile;
            progress?.EndTransfer(zipSummary);
        }

        public static void UploadDirectory(
            FtpProfile ftp,
            string localDirectory,
            ProcessProgress progress,
            Action<string> log,
            int globalStart,
            int globalEnd,
            string operationLabel = null,
            string snapshotProfileKey = null)
        {
            var label = string.IsNullOrWhiteSpace(operationLabel) ? "FTP" : operationLabel;
            if (ftp == null) throw new ArgumentNullException(nameof(ftp));
            if (string.IsNullOrWhiteSpace(localDirectory) || !Directory.Exists(localDirectory))
                throw new DirectoryNotFoundException("Cartella locale non trovata: " + localDirectory);
            Validate(ftp);
            var files = PublishFilterService.ListPublishFiles(localDirectory, ftp.ExcludePatterns);
            if (files.Length == 0)
                throw new InvalidOperationException("Nessun file da trasferire in Local path (incluse sottocartelle).");
            var remoteRoot = NormalizeRemoteRoot(ftp.RemotePath);
            var cleanHosting = ftp.CleanHosting;
            var useSnapshot = !cleanHosting;
            var snapshotStore = new TransferSnapshotStore();
            var snapshotKey = string.IsNullOrWhiteSpace(snapshotProfileKey) ? "default" : snapshotProfileKey.Trim();
            var previousSnapshot = useSnapshot ? snapshotStore.Load(snapshotKey) : null;
            var previousMap = previousSnapshot != null ? previousSnapshot.ToMap() : null;
            var currentSnapshotFiles = new List<TransferSnapshotFile>(files.Length);
            progress?.BeginTransfer(label + " Full", files.Length, globalStart, globalEnd);
            progress?.ReportPhase(globalStart, label + ": connessione a " + ftp.Host + "…");
            var uploaded = 0;
            var skipped = 0;
            using (var client = CreateClient(ftp))
            {
                log?.Invoke(label + ": connessione a " + ftp.Host + ":" + ftp.Port + (ftp.UseSsl ? " (FTPS)" : "") + "…");
                client.Connect();
                progress?.ReportPhase(
                    globalStart + Math.Max(1, (globalEnd - globalStart) / 20),
                    label + ": connesso, " + (cleanHosting ? "pulizia hosting + upload completo…" : "sync solo modificati…"));
                log?.Invoke(label + " Full: " + files.Length + " file → " + remoteRoot);
                if (useSnapshot)
                {
                    if (previousMap == null)
                        log?.Invoke(label + ": snapshot assente (key=" + snapshotKey + "), upload completo.");
                    else
                        log?.Invoke(label + ": snapshot caricato (key=" + snapshotKey + ", " + previousMap.Count + " file).");
                }
                else
                    log?.Invoke("PULISCI HOSTING: attiva — elimina tutto sotto " + remoteRoot + " e ricarica.");
                if (remoteRoot != "/")
                    EnsureRemoteDirectory(client, remoteRoot, log);
                if (cleanHosting)
                    WipeRemoteContents(client, remoteRoot, ftp.ExcludePatterns, log);
                foreach (var localFile in files)
                {
                    var relative = PublishFilterService.GetRelativePath(localDirectory, localFile).Replace('\\', '/');
                    var remoteFile = CombineRemote(remoteRoot, relative);
                    var localInfo = new FileInfo(localFile);
                    var totalBytes = localInfo.Length;
                    var localLastWriteUtc = localInfo.LastWriteTimeUtc;
                    currentSnapshotFiles.Add(new TransferSnapshotFile
                    {
                        relativename = relative,
                        sizeBytes = localInfo.Length,
                        lastWriteUtc = TransferSnapshotStore.FormatUtc(localLastWriteUtc)
                    });
                    if (useSnapshot && !ShouldUploadByRemoteAndSnapshot(
                            client, remoteFile, previousMap, relative, localInfo.Length, localLastWriteUtc,
                            out var skipReason))
                    {
                        skipped++;
                        progress?.ReportFile(relative);
                        log?.Invoke("↷  " + relative + " (" + skipReason + ")");
                        continue;
                    }
                    progress?.ReportByteProgress(relative, 0, totalBytes);
                    UploadStable(client, ftp, localFile, remoteFile, relative, totalBytes, progress, log);
                    progress?.ReportByteProgress(relative, totalBytes, totalBytes);
                    progress?.ReportFile(relative);
                    uploaded++;
                    log?.Invoke("✓  " + relative);
                }
                client.Disconnect();
            }
            snapshotStore.Save(snapshotKey, new TransferSnapshot { files = currentSnapshotFiles });
            var summary = label + " Full: caricati " + uploaded + " file"
                + (skipped > 0 ? ", saltati " + skipped : "")
                + " → " + remoteRoot;
            progress?.EndTransfer(summary);
        }

        /// <summary>
        /// Upload stile FileZilla/WinSCP: STOR su nome temporaneo, libera il target (DELE o RNFR→.np-old), RNTO sul nome finale.
        /// </summary>
        public static void UploadStable(
            FtpClient client,
            FtpProfile ftp,
            string localFile,
            string remoteFile,
            string displayName,
            long totalBytes,
            ProcessProgress progress,
            Action<string> log)
        {
            if (client == null) throw new ArgumentNullException(nameof(client));
            if (string.IsNullOrWhiteSpace(localFile) || !File.Exists(localFile))
                throw new FileNotFoundException("File locale non trovato.", localFile);
            if (string.IsNullOrWhiteSpace(remoteFile))
                throw new ArgumentException("Percorso remoto non valido.", nameof(remoteFile));
            Exception last = null;
            var prefs = Prefs();
            var tempSuffix = string.IsNullOrWhiteSpace(prefs.FtpTempSuffix)
                ? AppPreferences.DefaultFtpTempSuffix
                : prefs.FtpTempSuffix;
            var maxAttempts = prefs.FtpMaxUploadAttempts <= 0
                ? AppPreferences.DefaultFtpMaxUploadAttempts
                : prefs.FtpMaxUploadAttempts;
            var retrySleep = prefs.FtpRetrySleepMs < 0
                ? AppPreferences.DefaultFtpRetrySleepMs
                : prefs.FtpRetrySleepMs;
            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                var tempRemote = remoteFile + tempSuffix;
                try
                {
                    EnsureRemoteDirectory(client, GetRemoteDirectory(remoteFile), log);
                    TryDeleteRemoteFile(client, tempRemote);
                    var status = client.UploadFile(
                        localFile,
                        tempRemote,
                        FtpRemoteExists.Overwrite,
                        false,
                        FtpVerify.None,
                        p => OnFtpProgress(progress, displayName, p, totalBytes));
                    if (status == FtpStatus.Failed)
                        throw new InvalidOperationException("STOR temporaneo fallito: " + tempRemote);
                    PromoteTempToFinal(client, remoteFile, tempRemote, log);
                    return;
                }
                catch (Exception ex)
                {
                    last = ex;
                    log?.Invoke("FTP: tentativo " + attempt + "/" + maxAttempts
                        + " fallito " + displayName + " → " + remoteFile + " — " + FormatFtpError(ex));
                    TryDeleteRemoteFile(client, tempRemote);
                    if (attempt >= maxAttempts)
                        break;
                    Reconnect(client, ftp, log);
                    Thread.Sleep(retrySleep * attempt);
                }
            }
            throw new InvalidOperationException(
                "Upload fallito: " + displayName + " → " + remoteFile + " — " + FormatFtpError(last),
                last);
        }

        private static void PromoteTempToFinal(FtpClient client, string remoteFile, string tempRemote, Action<string> log)
        {
            var oldSuffix = string.IsNullOrWhiteSpace(Prefs().FtpOldSuffix)
                ? AppPreferences.DefaultFtpOldSuffix
                : Prefs().FtpOldSuffix;
            var oldRemote = remoteFile + oldSuffix;
            var targetExists = false;
            try { targetExists = client.FileExists(remoteFile); }
            catch { targetExists = true; }
            if (targetExists)
            {
                try
                {
                    client.DeleteFile(remoteFile);
                }
                catch (Exception)
                {
                    TryDeleteRemoteFile(client, oldRemote);
                    try
                    {
                        client.Rename(remoteFile, oldRemote);
                        log?.Invoke("FTP: file in uso rinominato → " + oldRemote);
                    }
                    catch (Exception renameEx)
                    {
                        throw new InvalidOperationException(
                            "Impossibile liberare il file remoto (probabile lock IIS): " + remoteFile
                            + " — " + FormatFtpError(renameEx),
                            renameEx);
                    }
                }
            }
            try
            {
                client.Rename(tempRemote, remoteFile);
            }
            catch (Exception renameFinal)
            {
                throw new InvalidOperationException(
                    "RNTO fallito: " + tempRemote + " → " + remoteFile + " — " + FormatFtpError(renameFinal),
                    renameFinal);
            }
            try
            {
                if (client.FileExists(oldRemote))
                    client.DeleteFile(oldRemote);
            }
            catch (Exception cleanupEx)
            {
                log?.Invoke("FTP: " + oldRemote + " non eliminabile (lock), verrà sostituito al prossimo deploy — "
                    + FormatFtpError(cleanupEx));
            }
        }

        private static void WipeRemoteContents(
            FtpClient client,
            string remoteRoot,
            IEnumerable<string> excludePatterns,
            Action<string> log)
        {
            if (string.IsNullOrWhiteSpace(remoteRoot) || remoteRoot == "/")
                throw new InvalidOperationException(
                    "Pulisci Hosting rifiutato: Percorso remoto non può essere la root '/'. Imposta una cartella specifica.");
            var excludes = NormalizeExcludePatterns(excludePatterns);
            if (excludes.Count > 0)
                log?.Invoke("PULISCI HOSTING: exclude attivi — " + string.Join(", ", excludes));
            var deleted = 0;
            var kept = 0;
            WipeRemoteRecursive(client, remoteRoot, remoteRoot, excludes, log, ref deleted, ref kept);
            log?.Invoke("PULISCI HOSTING: completata (" + deleted + " eliminati, " + kept + " conservati per exclude sotto " + remoteRoot + ").");
        }

        private static void WipeRemoteRecursive(
            FtpClient client,
            string remoteRoot,
            string currentDir,
            List<string> excludes,
            Action<string> log,
            ref int deleted,
            ref int kept)
        {
            FtpListItem[] items;
            try
            {
                items = client.GetListing(currentDir) ?? Array.Empty<FtpListItem>();
            }
            catch (Exception ex)
            {
                log?.Invoke("PULISCI HOSTING: listing non disponibile " + currentDir + ": " + ex.Message);
                return;
            }
            foreach (var item in items)
            {
                if (item == null) continue;
                var name = (item.Name ?? "").Trim().Replace('\\', '/');
                if (string.IsNullOrEmpty(name) || name == "." || name == "..") continue;
                if (name.Contains("/"))
                    name = name.Trim('/').Split('/').Last();
                var path = CombineRemote(currentDir, name);
                var relative = GetRelativeFromRemoteRoot(remoteRoot, path);
                if (item.Type == FtpObjectType.Directory)
                {
                    if (IsExcludedRemote(relative, name, excludes))
                    {
                        kept++;
                        log?.Invoke("PULISCI HOSTING: cartella conservata (escluso) " + path);
                        continue;
                    }
                    WipeRemoteRecursive(client, remoteRoot, path, excludes, log, ref deleted, ref kept);
                    try
                    {
                        var remaining = client.GetListing(path) ?? Array.Empty<FtpListItem>();
                        var hasContent = remaining.Any(x =>
                            x != null
                            && !string.IsNullOrWhiteSpace(x.Name)
                            && x.Name != "."
                            && x.Name != "..");
                        if (!hasContent)
                        {
                            client.DeleteDirectory(path);
                            deleted++;
                            log?.Invoke("PULISCI HOSTING: eliminata cartella vuota " + path);
                        }
                        else
                        {
                            kept++;
                            log?.Invoke("PULISCI HOSTING: cartella non vuota conservata " + path);
                        }
                    }
                    catch (Exception ex)
                    {
                        log?.Invoke("PULISCI HOSTING: impossibile eliminare cartella " + path + ": " + ex.Message);
                    }
                }
                else if (item.Type == FtpObjectType.File)
                {
                    if (IsExcludedRemote(relative, name, excludes))
                    {
                        kept++;
                        log?.Invoke("PULISCI HOSTING: file conservato (escluso) " + path);
                        continue;
                    }
                    try
                    {
                        client.DeleteFile(path);
                        deleted++;
                        log?.Invoke("PULISCI HOSTING: eliminato file " + path);
                    }
                    catch (Exception ex)
                    {
                        log?.Invoke("PULISCI HOSTING: impossibile eliminare " + path + ": " + ex.Message);
                    }
                }
            }
        }

        private static List<string> NormalizeExcludePatterns(IEnumerable<string> patterns)
        {
            if (patterns == null) return new List<string>();
            return patterns
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p.Trim().Replace('\\', '/'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static bool IsExcludedRemote(string relativePath, string fileName, List<string> excludes)
        {
            if (excludes == null || excludes.Count == 0) return false;
            relativePath = (relativePath ?? "").Replace('\\', '/').Trim('/');
            fileName = fileName ?? "";
            return excludes.Any(p =>
                PublishFilterService.MatchGlob(relativePath, p)
                || PublishFilterService.MatchGlob(fileName, p)
                || (!string.IsNullOrEmpty(relativePath)
                    && PublishFilterService.MatchGlob(relativePath + "/", p)));
        }

        private static string GetRelativeFromRemoteRoot(string remoteRoot, string remotePath)
        {
            var root = (remoteRoot ?? "/").Replace('\\', '/').TrimEnd('/');
            var path = (remotePath ?? "").Replace('\\', '/');
            if (root == "" || root == "/")
                return path.TrimStart('/');
            if (path.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase))
                return path.Substring(root.Length + 1);
            if (string.Equals(path, root, StringComparison.OrdinalIgnoreCase))
                return "";
            return path.TrimStart('/');
        }

        /// <summary>
        /// true = eseguire upload. Remoto assente → sempre upload; remoto presente → upload se snapshot non coincide col locale.
        /// </summary>
        private static bool ShouldUploadByRemoteAndSnapshot(
            FtpClient client,
            string remoteFile,
            Dictionary<string, TransferSnapshotFile> previousMap,
            string relativePath,
            long localSize,
            DateTime localLastWriteUtc,
            out string skipReason)
        {
            skipReason = "snapshot";
            if (!RemoteFileExists(client, remoteFile))
                return true;
            if (ShouldSkipBySnapshot(previousMap, relativePath, localSize, localLastWriteUtc))
                return false;
            return true;
        }

        private static bool RemoteFileExists(FtpClient client, string remoteFile)
        {
            if (client == null || string.IsNullOrWhiteSpace(remoteFile)) return false;
            try { return client.FileExists(remoteFile); }
            catch { return false; }
        }

        private static bool ShouldSkipBySnapshot(
            Dictionary<string, TransferSnapshotFile> previousMap,
            string relativePath,
            long localSize,
            DateTime localLastWriteUtc)
        {
            if (previousMap == null) return false;
            TransferSnapshotFile previous;
            if (!previousMap.TryGetValue(relativePath, out previous) || previous == null)
                return false;
            if (previous.sizeBytes != localSize) return false;
            DateTime previousUtc;
            if (!TransferSnapshotStore.TryParseUtc(previous.lastWriteUtc, out previousUtc))
                return false;
            var localUtc = localLastWriteUtc.Kind == DateTimeKind.Utc
                ? localLastWriteUtc
                : localLastWriteUtc.ToUniversalTime();
            return previousUtc.Ticks == localUtc.Ticks;
        }

        /// <summary>Mostra i byte e la percentuale comunicati dal trasferimento FTP.</summary>
        private static void OnFtpProgress(ProcessProgress progress, string displayName, FtpProgress p, long fallbackTotal)
        {
            if (progress == null || p == null) return;
            progress.ReportByteProgress(displayName, p.TransferredBytes, fallbackTotal, p.Progress);
        }

        private static void Validate(FtpProfile ftp)
        {
            if (string.IsNullOrWhiteSpace(ftp.Host))
                throw new InvalidOperationException("FTP Host non configurato.");
            if (string.IsNullOrWhiteSpace(ftp.Username))
                throw new InvalidOperationException("FTP Username non configurato.");
        }

        internal static FtpClient CreateClient(FtpProfile ftp)
        {
            var prefs = Prefs();
            var config = new FluentFTP.FtpConfig
            {
                EncryptionMode = ftp.UseSsl ? FtpEncryptionMode.Explicit : FtpEncryptionMode.None,
                ValidateAnyCertificate = true,
                DataConnectionType = ftp.UsePassiveMode
                    ? FtpDataConnectionType.PASV
                    : FtpDataConnectionType.PORT,
                SocketKeepAlive = true,
                ConnectTimeout = prefs.FtpConnectTimeoutMs <= 0
                    ? AppPreferences.DefaultFtpConnectTimeoutMs
                    : prefs.FtpConnectTimeoutMs,
                ReadTimeout = prefs.FtpReadTimeoutMs <= 0
                    ? AppPreferences.DefaultFtpReadTimeoutMs
                    : prefs.FtpReadTimeoutMs,
                DataConnectionConnectTimeout = prefs.FtpDataConnectTimeoutMs <= 0
                    ? AppPreferences.DefaultFtpDataConnectTimeoutMs
                    : prefs.FtpDataConnectTimeoutMs,
                RetryAttempts = prefs.FtpRetryAttempts < 0
                    ? AppPreferences.DefaultFtpRetryAttempts
                    : prefs.FtpRetryAttempts
            };
            var port = ftp.Port <= 0 ? 21 : ftp.Port;
            return new FtpClient(ftp.Host.Trim(), ftp.Username ?? "", ftp.Password ?? "", port, config);
        }

        private static void Reconnect(FtpClient client, FtpProfile ftp, Action<string> log)
        {
            log?.Invoke("FTP: riconnessione a " + (ftp != null ? ftp.Host : "?") + "…");
            try
            {
                if (client.IsConnected)
                    client.Disconnect();
            }
            catch { /* ignore */ }
            client.Connect();
        }

        private static string NormalizeRemoteRoot(string remotePath)
        {
            var root = (remotePath ?? "/").Trim().Replace('\\', '/');
            if (string.IsNullOrEmpty(root)) root = "/";
            if (!root.StartsWith("/")) root = "/" + root;
            root = root.TrimEnd('/');
            return root.Length == 0 ? "/" : root;
        }

        private static string CombineRemote(string remoteRoot, string relative)
        {
            relative = (relative ?? "").Replace('\\', '/').Trim('/');
            if (string.IsNullOrEmpty(relative))
                return remoteRoot == "/" ? "/" : remoteRoot;
            return remoteRoot == "/" ? "/" + relative : remoteRoot + "/" + relative;
        }

        private static string GetRemoteDirectory(string remoteFile)
        {
            if (string.IsNullOrWhiteSpace(remoteFile)) return "/";
            var idx = remoteFile.LastIndexOf('/');
            if (idx <= 0) return "/";
            var dir = remoteFile.Substring(0, idx);
            return string.IsNullOrEmpty(dir) ? "/" : dir;
        }

        private static void EnsureRemoteDirectory(FtpClient client, string remoteDir, Action<string> log)
        {
            if (string.IsNullOrWhiteSpace(remoteDir) || remoteDir == "/") return;
            var parts = remoteDir.Trim('/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            var current = "";
            foreach (var part in parts)
            {
                current += "/" + part;
                var exists = false;
                try { exists = client.DirectoryExists(current); }
                catch { exists = false; }
                if (exists) continue;
                log?.Invoke("FTP: creazione cartella " + current);
                try
                {
                    client.CreateDirectory(current, false);
                }
                catch (Exception)
                {
                    try
                    {
                        if (!client.DirectoryExists(current))
                            throw;
                    }
                    catch (Exception ex)
                    {
                        throw new InvalidOperationException("Impossibile creare cartella remota: " + current + " — " + FormatFtpError(ex), ex);
                    }
                }
            }
        }

        private static void TryDeleteRemoteFile(FtpClient client, string remotePath)
        {
            if (string.IsNullOrWhiteSpace(remotePath)) return;
            try
            {
                if (client.FileExists(remotePath))
                    client.DeleteFile(remotePath);
            }
            catch { /* ignore */ }
        }

        private static string FormatFtpError(Exception ex)
        {
            if (ex == null) return "";
            var parts = new List<string>();
            for (var cur = ex; cur != null; cur = cur.InnerException)
            {
                var msg = (cur.Message ?? "").Trim();
                if (msg.Length == 0) continue;
                var cmd = cur as FtpCommandException;
                if (cmd != null)
                    msg = "FTP " + cmd.CompletionCode + " " + msg;
                if (!parts.Any(p => p.IndexOf(msg, StringComparison.OrdinalIgnoreCase) >= 0))
                    parts.Add(msg);
            }
            return string.Join(" — ", parts);
        }
    }
}
