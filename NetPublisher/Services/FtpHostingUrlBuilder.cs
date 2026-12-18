using System;
using NetPublisher.Models;
using SoftStoreHelper.Publishing;

namespace NetPublisher.Services
{
    public static class FtpHostingUrlBuilder
    {
        public static string TryBuildFromRemotePath(string remotePath, string ftpHost = null)
        {
            var fromSsh = ProductPackagePublishing.HttpsUrlFromFtpRemotePath(
                FtpConnection.NormalizeRemotePath(remotePath));
            if (!string.IsNullOrWhiteSpace(fromSsh)) return fromSsh;
            return TryBuildFromFtpHostOnly(ftpHost, remotePath);
        }

        public static string TryBuildForSoftStorePackage(SolutionProfile profile, ConnectionStore connections)
        {
            if (profile == null) return "";
            var code = ResolveProductCode(profile);
            var ftp = profile.FtpZip;
            if (ftp == null || !ftp.Enabled) ftp = profile.Ftp;
            if (ftp == null || !ftp.Enabled) return "";
            FtpConfig resolved;
            try { resolved = connections != null ? connections.ResolveForUpload(ftp) : ftp; }
            catch { resolved = ftp; }
            var hostSeg = FirstPathSegment(resolved.RemotePath);
            if (string.IsNullOrWhiteSpace(hostSeg)) hostSeg = NormalizeFtpHost(resolved.Host);
            var pkgPath = ProductPackagePublishing.FtpRemotePathForProductPackage(hostSeg, code);
            return ProductPackagePublishing.NormalizeUrl(
                ProductPackagePublishing.HttpsUrlFromFtpRemotePath(pkgPath));
        }

        public static bool IsSoftStoreProductPackagePath(string remotePath) =>
            ProductPackagePublishing.IsProductPackagePath(remotePath);

        public static string MigrateProductPackagePath(string pathOrUrl) =>
            ProductPackagePublishing.MigrateToCanonicalPaths(pathOrUrl);

        public static string NormalizeUpdateUrl(string url) =>
            ProductPackagePublishing.NormalizeUrl(url);

        public static string TryFtpRemotePathFromUpdateUrl(string updateUrl)
        {
            var u = NormalizeUpdateUrl(updateUrl);
            if (u.Length == 0) return "";
            if (!u.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                && !u.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                return "";
            try
            {
                var uri = new Uri(u);
                var host = (uri.Host ?? "").Trim();
                if (host.Length == 0) return "";
                var path = (uri.AbsolutePath ?? "").Replace('\\', '/').TrimEnd('/');
                if (path.Length == 0) path = "/";
                return FtpConnection.NormalizeRemotePath("/" + host + path);
            }
            catch { return ""; }
        }

        private static string ResolveProductCode(SolutionProfile profile)
        {
            var code = (profile.SolutionName ?? "").Trim();
            return ProductPackagePublishing.SanitizeProductCode(code);
        }

        private static string FirstPathSegment(string remotePath)
        {
            var path = FtpConnection.NormalizeRemotePath(remotePath);
            var trimmed = path.TrimStart('/');
            var slash = trimmed.IndexOf('/');
            if (slash < 0) return trimmed;
            return trimmed.Substring(0, slash);
        }

        private static string TryBuildFromFtpHostOnly(string ftpHost, string remotePath = "/")
        {
            var host = NormalizeFtpHost(ftpHost);
            if (string.IsNullOrWhiteSpace(host)) return "";
            var path = FtpConnection.NormalizeRemotePath(remotePath);
            if (path == "/") return "https://" + host;
            return ("https://" + host + path).TrimEnd('/');
        }

        private static string NormalizeFtpHost(string host)
        {
            var h = (host ?? "").Trim();
            if (h.Length == 0) return "";
            if (h.StartsWith("ftp.", StringComparison.OrdinalIgnoreCase))
                h = h.Substring(4);
            return h.TrimEnd('/');
        }
    }
}
