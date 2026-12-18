using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentFTP;
using NetPublisher.Models;
using SoftStoreHelper.Publishing;
using FtpProfile = NetPublisher.Models.FtpConfig;
using FtpClientConfig = FluentFTP.FtpConfig;

namespace NetPublisher.Services
{
    public sealed class FtpSoftStorePackageVerifyResult
    {
        public bool Ok { get; set; }
        public string Summary { get; set; } = "";
        public string ZipFileName { get; set; } = "";
        public long ZipSizeBytes { get; set; }
        public bool HasManifest { get; set; }
    }

    /// <summary>Verifica manifest.json + ZIP sul server FTP (ProductPackages).</summary>
    public static class FtpSoftStorePackageVerify
    {
        public static FtpSoftStorePackageVerifyResult Verify(FtpProfile ftp, string expectedPackageId, Action<string> log)
        {
            var result = new FtpSoftStorePackageVerifyResult();
            if (ftp == null)
            {
                result.Summary = "FTP non configurato per verifica alternativa.";
                return result;
            }
            if (string.IsNullOrWhiteSpace(ftp.Host) || string.IsNullOrWhiteSpace(ftp.Username))
            {
                result.Summary = "Host/Username FTP mancanti.";
                return result;
            }
            var remoteDir = FtpConnection.NormalizeRemotePath(ftp.RemotePath);
            log?.Invoke("FTP: " + ftp.Host + ":" + (ftp.Port <= 0 ? 21 : ftp.Port) + remoteDir);
            using (var client = CreateClient(ftp))
            {
                client.Connect();
                try
                {
                    if (!client.DirectoryExists(remoteDir))
                    {
                        result.Summary = "Cartella FTP assente: " + remoteDir;
                        return result;
                    }
                    var listing = client.GetListing(remoteDir);
                    var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    long zipSize = 0;
                    foreach (var item in listing)
                    {
                        if (item == null || item.Type != FtpObjectType.File) continue;
                        var name = (item.Name ?? "").Trim();
                        if (name.Length == 0) continue;
                        files.Add(name);
                        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                        {
                            result.ZipFileName = name;
                            zipSize = item.Size;
                        }
                    }
                    result.HasManifest = files.Contains("manifest.json");
                    if (!result.HasManifest)
                    {
                        result.Summary = "Su FTP manca manifest.json in " + remoteDir;
                        return result;
                    }
                    var zipName = result.ZipFileName;
                    if (string.IsNullOrWhiteSpace(zipName))
                    {
                        var code = (expectedPackageId ?? "").Trim();
                        if (string.IsNullOrWhiteSpace(code))
                        {
                            var seg = remoteDir.TrimEnd('/').Replace('\\', '/');
                            var idx = seg.LastIndexOf('/');
                            if (idx >= 0) code = seg.Substring(idx + 1);
                        }
                        if (!string.IsNullOrWhiteSpace(code))
                            zipName = code.Trim().ToUpperInvariant() + ".zip";
                    }
                    if (string.IsNullOrWhiteSpace(zipName) || !files.Contains(zipName))
                    {
                        result.Summary = "Su FTP manca il file ZIP (atteso "
                            + (zipName ?? "?") + ") in " + remoteDir;
                        return result;
                    }
                    result.ZipFileName = zipName;
                    if (zipSize <= 0)
                    {
                        var path = remoteDir.TrimEnd('/') + "/" + zipName;
                        zipSize = client.GetFileSize(path);
                    }
                    result.ZipSizeBytes = zipSize;
                    result.Ok = true;
                    result.Summary = "FTP ok: manifest.json + " + zipName
                        + (zipSize > 0 ? " (" + FormatBytes(zipSize) + ")" : "");
                    return result;
                }
                finally
                {
                    if (client.IsConnected) client.Disconnect();
                }
            }
        }

        public static FtpProfile ResolveProductPackageFtp(SolutionProfile profile, ConnectionStore connections)
        {
            if (profile == null) return null;
            FtpProfile pick = null;
            if (profile.FtpZip != null && profile.FtpZip.Enabled
                && FtpHostingUrlBuilder.IsSoftStoreProductPackagePath(profile.FtpZip.RemotePath))
                pick = profile.FtpZip;
            else if (profile.Ftp != null && profile.Ftp.Enabled
                && FtpHostingUrlBuilder.IsSoftStoreProductPackagePath(profile.Ftp.RemotePath))
                pick = profile.Ftp;
            else if (profile.FtpZip != null && profile.FtpZip.Enabled)
                pick = profile.FtpZip;
            else if (profile.Ftp != null && profile.Ftp.Enabled)
                pick = profile.Ftp;
            if (pick == null) return null;
            pick.RemotePath = ProductPackagePublishing.MigrateToCanonicalPaths(pick.RemotePath);
            try
            {
                return connections != null ? connections.ResolveForUpload(pick) : pick;
            }
            catch
            {
                return pick;
            }
        }

        private static FtpClient CreateClient(FtpProfile ftp)
        {
            var config = new FtpClientConfig
            {
                EncryptionMode = ftp.UseSsl ? FtpEncryptionMode.Explicit : FtpEncryptionMode.None,
                ValidateAnyCertificate = true,
                DataConnectionType = ftp.UsePassiveMode
                    ? FtpDataConnectionType.AutoPassive
                    : FtpDataConnectionType.AutoActive
            };
            var port = ftp.Port <= 0 ? 21 : ftp.Port;
            return new FtpClient(ftp.Host.Trim(), ftp.Username ?? "", ftp.Password ?? "", port, config);
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            var kb = bytes / 1024.0;
            if (kb < 1024) return kb.ToString("0.#") + " KB";
            return (kb / 1024.0).ToString("0.#") + " MB";
        }
    }
}
