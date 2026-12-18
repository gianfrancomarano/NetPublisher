using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using NetPublisher.Models;
using NetPublisher.UI;

namespace NetPublisher.Services
{
    public static class ZipPackageService
    {
        private const string TempRootFolderName = "NetPublisher";

        public static bool WantsZip(string transferMode)
        {
            return string.Equals(transferMode, "Zip", StringComparison.OrdinalIgnoreCase);
        }

        public static bool WantsFull(string transferMode)
        {
            return !WantsZip(transferMode);
        }

        /// <summary>Crea uno ZIP della cartella publish (solo pattern Escludi del profilo FTP).</summary>
        public static string CreateZipFromPublish(
            SolutionProfile profile,
            FtpConfig ftp,
            string publishDir,
            Action<string> log,
            ProcessProgress progress = null,
            int globalStart = 0,
            int globalEnd = 100)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            var files = CollectPublishFiles(publishDir, ftp);
            var zipName = ResolveZipFileName(profile, ftp);
            var zipPath = Path.Combine(GetTempZipDirectory(profile), zipName);
            return WriteZipFromFiles(
                publishDir, files, zipPath, "Compressione ZIP", log, progress, globalStart, globalEnd);
        }

        /// <summary>Crea uno ZIP di una cartella arbitraria.</summary>
        public static string CreateZipFromDirectory(
            string sourceDir,
            string zipPath,
            Action<string> log,
            ProcessProgress progress = null,
            int globalStart = 0,
            int globalEnd = 100)
        {
            if (string.IsNullOrWhiteSpace(sourceDir) || !Directory.Exists(sourceDir))
                throw new DirectoryNotFoundException("Cartella sorgente non trovata: " + sourceDir);
            var files = Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories);
            if (files.Length == 0)
                throw new InvalidOperationException("Nessun file da comprimere in: " + sourceDir);
            return WriteZipFromFiles(
                sourceDir, files, zipPath, "Compressione ZIP", log, progress, globalStart, globalEnd);
        }

        /// <summary>Crea uno ZIP contenente un solo file.</summary>
        public static string CreateZipFromSingleFile(
            string sourceFilePath,
            string zipPath,
            Action<string> log,
            ProcessProgress progress = null,
            int globalStart = 0,
            int globalEnd = 100)
        {
            if (string.IsNullOrWhiteSpace(sourceFilePath) || !File.Exists(sourceFilePath))
                throw new FileNotFoundException("File da comprimere non trovato.", sourceFilePath);
            EnsureParentDirectory(zipPath);
            if (File.Exists(zipPath))
            {
                File.SetAttributes(zipPath, FileAttributes.Normal);
                File.Delete(zipPath);
            }
            var entryName = Path.GetFileName(sourceFilePath);
            log?.Invoke("Creazione ZIP: " + zipPath + " (1 file: " + entryName + ")");
            progress?.BeginTransfer("Compressione ZIP", 1, globalStart, globalEnd);
            progress?.ReportPhase(globalStart, "Compressione ZIP" + Environment.NewLine + entryName);
            using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                archive.CreateEntryFromFile(sourceFilePath, entryName, CompressionLevel.Optimal);
            progress?.ReportFile(entryName);
            var info = new FileInfo(zipPath);
            var summary = "ZIP pronto: " + info.Name + " (" + FormatBytes(info.Length) + ")";
            progress?.EndTransfer(summary);
            log?.Invoke(summary);
            return zipPath;
        }

        /// <summary>Crea uno ZIP della cartella publish con nome file esplicito (es. {CODICE}.zip SoftStore).</summary>
        public static string CreateZipFromPublishNamed(
            SolutionProfile profile,
            FtpConfig ftp,
            string publishDir,
            string zipFileName,
            Action<string> log,
            ProcessProgress progress = null,
            int globalStart = 0,
            int globalEnd = 100)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            var files = CollectPublishFiles(publishDir, ftp);
            var name = (zipFileName ?? "").Trim();
            if (string.IsNullOrWhiteSpace(name))
                name = ResolveZipFileName(profile, ftp);
            if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                name += ".zip";
            name = SanitizeFileName(name);
            var zipPath = Path.Combine(GetTempZipDirectory(profile), name);
            return WriteZipFromFiles(
                publishDir, files, zipPath, "Compressione ZIP", log, progress, globalStart, globalEnd);
        }

        /// <summary>Path temporaneo per zip monofile.</summary>
        public static string CreateTempZipPath(SolutionProfile profile, string zipFileName)
        {
            var name = SanitizeFileName(zipFileName ?? "package.zip");
            if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                name += ".zip";
            return Path.Combine(GetTempZipDirectory(profile), name);
        }

        public static string ResolveZipFileName(SolutionProfile profile, FtpConfig ftp)
        {
            var template = ftp != null && !string.IsNullOrWhiteSpace(ftp.ZipFileNameTemplate)
                ? ftp.ZipFileNameTemplate.Trim()
                : "{name}.zip";
            var name = SanitizeFileName(string.IsNullOrWhiteSpace(profile.SolutionName) ? "publish" : profile.SolutionName);
            var date = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            var fileName = template
                .Replace("{name}", name)
                .Replace("{date}", date)
                .Replace("{version}", date);
            fileName = SanitizeFileName(fileName);
            if (!fileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                fileName += ".zip";
            return fileName;
        }

        /// <summary>%TEMP%\NetPublisher\[solution]\</summary>
        public static string GetTempZipDirectory(SolutionProfile profile)
        {
            var solution = SanitizeFileName(
                profile != null && !string.IsNullOrWhiteSpace(profile.SolutionName)
                    ? profile.SolutionName
                    : "publish");
            if (solution.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                solution = Path.GetFileNameWithoutExtension(solution);
            var dir = Path.Combine(Path.GetTempPath(), TempRootFolderName, solution);
            Directory.CreateDirectory(dir);
            return dir;
        }

        /// <summary>Compat: stesso percorso temporaneo (ex LocalAppData\packages).</summary>
        public static string GetPackagesDirectory(SolutionProfile profile)
        {
            return GetTempZipDirectory(profile);
        }

        /// <summary>Elimina lo zip di lavoro se sotto %TEMP%\NetPublisher\.</summary>
        public static void TryDeleteWorkingZip(string zipPath, Action<string> log = null)
        {
            if (string.IsNullOrWhiteSpace(zipPath) || !File.Exists(zipPath)) return;
            try
            {
                var full = Path.GetFullPath(zipPath);
                var tempRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), TempRootFolderName));
                if (!full.StartsWith(tempRoot, StringComparison.OrdinalIgnoreCase)) return;
                File.SetAttributes(full, FileAttributes.Normal);
                File.Delete(full);
                log?.Invoke("ZIP temporaneo rimosso: " + full);
            }
            catch (Exception ex)
            {
                log?.Invoke("Impossibile rimuovere ZIP temporaneo: " + ex.Message);
            }
        }

        private static string[] CollectPublishFiles(string publishDir, FtpConfig ftp)
        {
            if (string.IsNullOrWhiteSpace(publishDir) || !Directory.Exists(publishDir))
                throw new DirectoryNotFoundException("Cartella publish non trovata: " + publishDir);
            var files = PublishFilterService.ListPublishFiles(
                publishDir, ftp != null ? ftp.ExcludePatterns : null);
            if (files.Length == 0)
                throw new InvalidOperationException("Nessun file da comprimere nella cartella di pubblicazione.");
            return files;
        }

        private static string WriteZipFromFiles(
            string rootDir,
            string[] files,
            string zipPath,
            string logPrefix,
            Action<string> log,
            ProcessProgress progress,
            int globalStart,
            int globalEnd)
        {
            EnsureParentDirectory(zipPath);
            if (File.Exists(zipPath))
            {
                File.SetAttributes(zipPath, FileAttributes.Normal);
                File.Delete(zipPath);
            }
            var totale = files != null ? files.Length : 0;
            log?.Invoke(logPrefix + ": " + zipPath + " (" + totale + " file, root + sottocartelle)");
            progress?.BeginTransfer(logPrefix, totale, globalStart, globalEnd);
            progress?.ReportPhase(globalStart, logPrefix + Environment.NewLine + "0/" + totale);
            using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                foreach (var file in files)
                {
                    var entryName = PublishFilterService.GetRelativePath(rootDir, file).Replace('\\', '/');
                    archive.CreateEntryFromFile(file, entryName, CompressionLevel.Optimal);
                    log?.Invoke("zip   " + entryName);
                    progress?.ReportFile(entryName);
                }
            }
            var info = new FileInfo(zipPath);
            var summary = "ZIP pronto: " + info.Name + " (" + FormatBytes(info.Length) + ", " + totale + " file)";
            progress?.EndTransfer(summary);
            log?.Invoke(summary);
            return zipPath;
        }

        private static void EnsureParentDirectory(string zipPath)
        {
            var dir = Path.GetDirectoryName(zipPath);
            if (!string.IsNullOrWhiteSpace(dir))
                Directory.CreateDirectory(dir);
        }

        private static string SanitizeFileName(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "package.zip";
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(value.Length);
            foreach (var ch in value)
                sb.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
            var result = sb.ToString().Trim();
            return string.IsNullOrWhiteSpace(result) ? "package.zip" : result;
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.00") + " MB";
        }
    }
}
