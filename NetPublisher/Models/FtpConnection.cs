using System;

namespace NetPublisher.Models
{
    /// <summary>Impostazioni host FTP riutilizzabili tra più profili (NetPublisher.db).</summary>
    public class FtpConnection
    {
        public string Id { get; set; }
        public string Name { get; set; } = "";
        public string Host { get; set; } = "";
        public int Port { get; set; } = 21;
        public string Username { get; set; } = "";
        public string Password { get; set; } = "";
        public bool UseSsl { get; set; } = true;
        public bool UsePassiveMode { get; set; } = true;
        /// <summary>Per pubblicazione Completo: elimina sotto il percorso remoto prima del trasferimento.</summary>
        public bool CleanHosting { get; set; }

        public static FtpConnection CreateNew(string name)
        {
            return new FtpConnection
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = name ?? "",
                Port = 21,
                UseSsl = true,
                UsePassiveMode = true
            };
        }

        public void ApplyHostSettingsTo(FtpConfig ftp)
        {
            if (ftp == null) return;
            ftp.Host = Host ?? "";
            ftp.Port = Port <= 0 ? 21 : Port;
            ftp.Username = Username ?? "";
            ftp.Password = Password ?? "";
            ftp.UseSsl = UseSsl;
            ftp.UsePassiveMode = UsePassiveMode;
            ftp.ConnectionId = Id;
            ftp.CleanHosting = CleanHosting;
        }

        public void ReadHostSettingsFrom(FtpConfig ftp)
        {
            if (ftp == null) return;
            Host = ftp.Host ?? "";
            Port = ftp.Port <= 0 ? 21 : ftp.Port;
            Username = ftp.Username ?? "";
            Password = ftp.Password ?? "";
            UseSsl = ftp.UseSsl;
            UsePassiveMode = ftp.UsePassiveMode;
        }

        public static string NormalizeRemotePath(string path)
        {
            var root = (path ?? "/").Trim().Replace('\\', '/');
            if (string.IsNullOrEmpty(root)) root = "/";
            if (!root.StartsWith("/")) root = "/" + root;
            if (root.Length > 1) root = root.TrimEnd('/');
            return root;
        }
    }
}
