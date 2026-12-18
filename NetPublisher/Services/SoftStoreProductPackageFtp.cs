using System;
using System.IO;
using NetPublisher.Models;
using NetPublisher.UI;
using SoftStoreHelper.Publishing;
using FtpProfile = NetPublisher.Models.FtpConfig;

namespace NetPublisher.Services
{
    /// <summary>
    /// Upload Compresso: {CODICE}.zip + manifest.json sul Percorso remoto del profilo
    /// (fallback SoftStore ProductPackages/{CODICE} se path vuoto o «/»).
    /// </summary>
    public static class SoftStoreProductPackageFtp
    {
        public static string ResolveProductCode(SolutionProfile profile)
        {
            if (profile != null && !string.IsNullOrWhiteSpace(profile.SolutionName))
                return ProductPackagePublishing.SanitizeProductCode(profile.SolutionName);
            return ProductPackagePublishing.SanitizeProductCode("_UNKNOWN");
        }

        /// <summary>
        /// Se Percorso remoto è vuoto o solo «/», imposta il default SoftStore ProductPackages/{CODICE}.
        /// Altrimenti lascia il path impostato in UI (es. App_Data/Runtime).
        /// </summary>
        public static void EnsureRemotePathOrDefaultProductPackages(FtpProfile ftp, string productCode)
        {
            if (ftp == null) throw new ArgumentNullException(nameof(ftp));
            var current = FtpConnection.NormalizeRemotePath(ftp.RemotePath);
            if (!string.IsNullOrWhiteSpace(current) && current != "/")
                return;

            var code = ProductPackagePublishing.SanitizeProductCode(productCode);
            var hostSeg = FirstFtpHostSegment(ftp.RemotePath, ftp.Host);
            ftp.RemotePath = ProductPackagePublishing.FtpRemotePathForProductPackage(hostSeg, code);
        }

        /// <summary>Upload zip + manifest.json sul Percorso remoto del profilo (fallback ProductPackages se vuoto).</summary>
        public static void UploadZipAndManifest(
            FtpProfile ftp,
            string localZipPath,
            string productCode,
            ProcessProgress progress,
            Action<string> log,
            int globalStart,
            int globalEnd,
            string operationLabel)
        {
            if (ftp == null) throw new ArgumentNullException(nameof(ftp));
            if (string.IsNullOrWhiteSpace(localZipPath) || !File.Exists(localZipPath))
                throw new FileNotFoundException("ZIP SoftStore non trovato.", localZipPath);
            var code = ProductPackagePublishing.SanitizeProductCode(productCode);
            var zipName = ProductPackagePublishing.ZipFileNameFor(code);
            EnsureRemotePathOrDefaultProductPackages(ftp, code);
            var remote = FtpConnection.NormalizeRemotePath(ftp.RemotePath);
            var label = operationLabel ?? "SoftStore";
            log?.Invoke(label + ": remoto " + remote
                + " (" + zipName + " + " + ProductPackagePublishing.ManifestFileName + ")");
            var manifestPath = ProductPackageManifest.WriteBesideZip(localZipPath, zipName);
            var span = Math.Max(1, globalEnd - globalStart);
            var mid = globalStart + span / 2;
            FtpUploadService.UploadFile(
                ftp,
                localZipPath,
                zipName,
                progress,
                log,
                globalStart,
                mid,
                operationLabel);
            FtpUploadService.UploadFile(
                ftp,
                manifestPath,
                ProductPackagePublishing.ManifestFileName,
                progress,
                log,
                mid,
                globalEnd,
                operationLabel);
            log?.Invoke(label + ": upload completato su " + remote
                + " (sostituisce eventuale pacchetto precedente).");
        }

        public static string FirstFtpHostSegment(string remotePath, string ftpHost)
        {
            var path = FtpConnection.NormalizeRemotePath(remotePath ?? "");
            var trimmed = path.TrimStart('/');
            var slash = trimmed.IndexOf('/');
            if (slash > 0)
            {
                var seg = trimmed.Substring(0, slash);
                if (seg.IndexOf('.') > 0) return seg;
            }
            var h = (ftpHost ?? "").Trim();
            if (h.StartsWith("ftp.", StringComparison.OrdinalIgnoreCase)) h = h.Substring(4);
            return h.TrimEnd('/');
        }
    }
}
