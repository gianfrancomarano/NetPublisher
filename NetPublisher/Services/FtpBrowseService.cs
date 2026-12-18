using System;
using System.Collections.Generic;
using System.Linq;
using FluentFTP;
using NetPublisher.Models;
using FtpProfile = NetPublisher.Models.FtpConfig;

namespace NetPublisher.Services
{
    public static class FtpBrowseService
    {
        public static IList<string> ListDirectories(FtpProfile ftp, string remotePath)
        {
            if (ftp == null) throw new ArgumentNullException(nameof(ftp));
            Validate(ftp);
            var path = FtpConnection.NormalizeRemotePath(remotePath);
            using (var client = CreateClient(ftp))
            {
                client.Connect();
                try
                {
                    var items = client.GetListing(path);
                    return items
                        .Where(i => i != null && i.Type == FtpObjectType.Directory)
                        .Select(i => NormalizeListedPath(path, i))
                        .Where(p => !string.IsNullOrWhiteSpace(p))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
                finally
                {
                    if (client.IsConnected) client.Disconnect();
                }
            }
        }

        private static string NormalizeListedPath(string parent, FtpListItem item)
        {
            if (item == null) return null;
            var name = (item.Name ?? "").Trim().Replace('\\', '/');
            if (name == "." || name == "..") return null;
            if (!string.IsNullOrWhiteSpace(item.FullName))
            {
                var full = item.FullName.Trim().Replace('\\', '/');
                if (!full.StartsWith("/")) full = "/" + full;
                return FtpConnection.NormalizeRemotePath(full);
            }
            if (string.IsNullOrWhiteSpace(name)) return null;
            if (name.StartsWith("/"))
                return FtpConnection.NormalizeRemotePath(name);
            if (parent == "/")
                return FtpConnection.NormalizeRemotePath("/" + name.TrimStart('/'));
            return FtpConnection.NormalizeRemotePath(parent.TrimEnd('/') + "/" + name.TrimStart('/'));
        }

        private static void Validate(FtpProfile ftp)
        {
            if (string.IsNullOrWhiteSpace(ftp.Host))
                throw new InvalidOperationException("FTP Host non configurato.");
            if (string.IsNullOrWhiteSpace(ftp.Username))
                throw new InvalidOperationException("FTP Username non configurato.");
        }

        private static FtpClient CreateClient(FtpProfile ftp)
        {
            var config = new FluentFTP.FtpConfig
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
    }
}
