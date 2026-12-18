using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace NetPublisher.Models
{
    public class SolutionProfile
    {
        public string ProfileId { get; set; }
        public string SolutionName { get; set; }
        public string SolutionPath { get; set; }
        /// <summary>Csproj scelto per pubblicazione (.pubxml); vuoto = rilevamento automatico.</summary>
        public string PublishProjectPath { get; set; } = "";
        /// <summary>Nome profilo publish VS (.pubxml senza estensione); vuoto = rilevamento automatico.</summary>
        public string PublishProfileName { get; set; } = "";
        public string CreationDate { get; set; }
        public string LastUsed { get; set; }
        public bool IsActive { get; set; }
        /// <summary>Usato solo se la solution non ha PublishUrl/.pubxml.</summary>
        public string PublishDirectoryOverride { get; set; } = "";
        /// <summary>FTP upload file-per-file (Full). Stessa cartella publish locale.</summary>
        public FtpConfig Ftp { get; set; }
        /// <summary>FTP upload come ZIP. Config distinta (server/path propri).</summary>
        public FtpConfig FtpZip { get; set; }
        public GitConfig Git { get; set; }
        /// <summary>Legacy: non comanda più il tab. Il percorso, se presente, diventa la prima riga di CopyTargets.</summary>
        public bool CopyEnabled { get; set; }
        /// <summary>Legacy: un solo percorso. All'apertura entra in CopyTargets.</summary>
        public string CopyPath { get; set; } = "";
        /// <summary>Cartelle locali o share dove copiare Pubblicato.</summary>
        public List<CopyTarget> CopyTargets { get; set; } = new List<CopyTarget>();
        public List<string> DeploymentOrder { get; set; }

        /// <summary>Visibilità tab pubblicazione (null = default true su profili legacy).</summary>
        public bool? ShowTabCompleto { get; set; }
        public bool? ShowTabCompresso { get; set; }
        public bool? ShowTabGit { get; set; }
        public bool? ShowTabCopia { get; set; }

        public static SolutionProfile CreateDefault(string solutionName, string solutionPath)
        {
            var now = DateTime.UtcNow.ToString("o");
            return new SolutionProfile
            {
                ProfileId = Guid.NewGuid().ToString(),
                SolutionName = solutionName,
                SolutionPath = solutionPath,
                CreationDate = now,
                LastUsed = now,
                IsActive = true,
                Ftp = new FtpConfig { TransferMode = FtpTransferMode.Full },
                FtpZip = new FtpConfig { TransferMode = FtpTransferMode.Zip },
                Git = new GitConfig(),
                DeploymentOrder = new List<string> { "FTP", "FTPZip", "Git" },
                ShowTabCompleto = true,
                ShowTabCompresso = true,
                ShowTabGit = true,
                ShowTabCopia = true
            };
        }

        public bool IsShowTabCompleto() { return ShowTabCompleto != false; }
        public bool IsShowTabCompresso() { return ShowTabCompresso != false; }
        public bool IsShowTabGit() { return ShowTabGit != false; }
        public bool IsShowTabCopia() { return ShowTabCopia != false; }

        public static void NormalizeTabVisibility(SolutionProfile profile)
        {
            if (profile == null) return;
            profile.ShowTabCompleto = profile.ShowTabCompleto ?? true;
            profile.ShowTabCompresso = profile.ShowTabCompresso ?? true;
            profile.ShowTabGit = profile.ShowTabGit ?? true;
            profile.ShowTabCopia = profile.ShowTabCopia ?? true;
            PrepareCopyTargets(profile);
        }

        /// <summary>Porta il vecchio percorso singolo nella griglia e lo svuota.</summary>
        public static void PrepareCopyTargets(SolutionProfile profile)
        {
            if (profile == null) return;
            if (profile.CopyTargets == null)
                profile.CopyTargets = new List<CopyTarget>();
            if (profile.CopyTargets.Count == 0 && !string.IsNullOrWhiteSpace(profile.CopyPath))
                profile.CopyTargets.Add(new CopyTarget { Path = profile.CopyPath.Trim() });
            profile.CopyPath = "";
            profile.CopyEnabled = false;
        }

        /// <summary>Percorsi di Copia Locale compilati, senza righe vuote.</summary>
        public static List<string> ListCopyPaths(SolutionProfile profile)
        {
            var list = new List<string>();
            if (profile == null || profile.CopyTargets == null) return list;
            foreach (var item in profile.CopyTargets)
            {
                var path = item == null ? "" : (item.Path ?? "").Trim();
                if (path.Length == 0) continue;
                list.Add(path);
            }
            return list;
        }
    }

    /// <summary>Una cartella di destinazione della Copia Locale.</summary>
    public class CopyTarget : INotifyPropertyChanged
    {
        private string _path = "";

        public string Path
        {
            get { return _path; }
            set
            {
                var next = value ?? "";
                if (string.Equals(_path, next, StringComparison.Ordinal)) return;
                _path = next;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Path)));
            }
        }

        public event PropertyChangedEventHandler PropertyChanged;
    }

    public static class FtpTransferMode
    {
        public const string Full = "Full";
        public const string Zip = "Zip";
    }

    public class FtpConfig
    {
        public bool Enabled { get; set; }
        /// <summary>Id connessione host condivisa in NetPublisher.db (opzionale).</summary>
        public string ConnectionId { get; set; } = "";
        public string Host { get; set; } = "";
        public int Port { get; set; } = 21;
        public string Username { get; set; } = "";
        public string Password { get; set; } = "";
        public string RemotePath { get; set; } = "/";
        /// <summary>Legacy JSON: ignorato. Origine upload = PublishUrl della solution.</summary>
        public string LocalPath { get; set; } = "";
        public bool UseSsl { get; set; } = true;
        public bool UsePassiveMode { get; set; } = true;
        /// <summary>Fissato dal tab: Full oppure Zip (no Both).</summary>
        public string TransferMode { get; set; } = FtpTransferMode.Full;
        /// <summary>Usato solo in mode Zip.</summary>
        public string ZipFileNameTemplate { get; set; } = "{name}.zip";
        /// <summary>Legacy JSON: ignorato. Full usa sempre snapshot (solo modificati) salvo CleanHosting.</summary>
        public bool OnlyChanged { get; set; } = true;
        /// <summary>Full: elimina tutto sotto Percorso remoto e ricarica tutti i file. Non persistito nel profilo (solo sessione UI).</summary>
        public bool CleanHosting { get; set; }
        public string Direction { get; set; } = PublishDirection.UploadOnly;
        public List<string> ExcludePatterns { get; set; } = new List<string>
        {
            "*.pdb",
            "*.xml",
            "appsettings.Development.json",
            "*.log"
        };
    }

    public class GitConfig
    {
        public bool Enabled { get; set; }
        /// <summary>Id connessione Git in NetPublisher.db (credenziali PAT).</summary>
        public string ConnectionId { get; set; } = "";
        /// <summary>Cartella repository locale (editabile; auto-rilevata dalla solution).</summary>
        public string RepositoryPath { get; set; } = "";
        /// <summary>URL del remote (https/ssh). Usato da init / configura remote.</summary>
        public string RemoteUrl { get; set; } = "";
        public string RemoteName { get; set; } = "origin";
        public string Branch { get; set; } = "main";
        public string CommitMessageTemplate { get; set; } = "Deploy v{version} - {date}";
        public bool AutoCommit { get; set; }
        public bool AutoPush { get; set; }
        public bool TagVersion { get; set; }
        /// <summary>Null sui profili già salvati: vale come acceso.</summary>
        public bool? DistributeSources { get; set; }
        /// <summary>Null sui profili già salvati: vale come acceso.</summary>
        public bool? DistributeRelease { get; set; }

        public bool WantsSources() { return DistributeSources != false; }
        public bool WantsRelease() { return DistributeRelease != false; }
        public string TagPrefix { get; set; } = "v";
        public string Direction { get; set; } = PublishDirection.UploadOnly;
    }

    public static class PublishDirection
    {
        public const string UploadOnly = "UploadOnly";

        public static void EnsureUploadOnly(SolutionProfile profile)
        {
            if (profile == null) return;
            if (profile.Ftp != null)
            {
                profile.Ftp.Direction = UploadOnly;
                profile.Ftp.TransferMode = FtpTransferMode.Full;
            }
            if (profile.FtpZip != null)
            {
                profile.FtpZip.Direction = UploadOnly;
                profile.FtpZip.TransferMode = FtpTransferMode.Zip;
            }
            if (profile.Git != null)
                profile.Git.Direction = UploadOnly;
        }
    }
}
