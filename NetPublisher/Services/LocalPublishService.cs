using System;
using System.IO;
using NetPublisher.Models;

namespace NetPublisher.Services
{
    /// <summary>Individua la destinazione di pubblicazione locale configurata nel profilo.</summary>
    public static class LocalPublishService
    {
        /// <summary>Solo PublishUrl/PublishDir da profilo .pubxml. Vuoto se assente.</summary>
        public static string TryGetSolutionPublishDirectory(SolutionProfile profile)
        {
            if (profile == null) return "";
            return PublishDirectoryResolver.FromVisualStudio(profile.SolutionPath, profile.PublishProjectPath, profile.PublishProfileName);
        }

        /// <summary>PublishUrl VS se presente, altrimenti PublishDirectoryOverride del profilo.</summary>
        public static string GetPublishDirectory(SolutionProfile profile)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (string.IsNullOrWhiteSpace(profile.SolutionPath) || !File.Exists(profile.SolutionPath))
                throw new FileNotFoundException("File soluzione non trovato.", profile.SolutionPath);
            var fromVs = TryGetSolutionPublishDirectory(profile);
            if (!string.IsNullOrWhiteSpace(fromVs))
                return fromVs;
            var over = PublishDirectoryResolver.FromOverride(profile.SolutionPath, profile.PublishDirectoryOverride);
            if (!string.IsNullOrWhiteSpace(over))
                return over;
            throw new InvalidOperationException(
                "Nessun PublishUrl nella solution. Configura la pubblicazione in Visual Studio (.pubxml) oppure seleziona un Percorso pubblicazione.");
        }

        /// <summary>Origine FTP: percorso pubblicazione (VS o override).</summary>
        public static string ResolveFtpLocalDirectory(SolutionProfile profile, FtpConfig ftp)
        {
            return GetPublishDirectory(profile);
        }

        public static string TryGetPublishDirectory(SolutionProfile profile)
        {
            try { return GetPublishDirectory(profile); }
            catch { return ""; }
        }
    }
}
