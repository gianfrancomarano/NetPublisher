using System;
using System.IO;

namespace NetPublisher.Services
{
    /// <summary>Risolve la destinazione locale di pubblicazione condivisa da NetPublisher e SSP.</summary>
    internal static class PublishDirectoryResolver
    {
        /// <summary>Legge il percorso di pubblicazione dal profilo Visual Studio selezionato.</summary>
        public static string FromVisualStudio(string solution, string project, string profile)
        {
            if (!File.Exists(solution))
                return "";
            try
            {
                var info = SolutionBuildDetector.Detect(solution, NetPublisherProjectPath.Resolve(solution, project), profile);
                var directory = Path.GetDirectoryName(info.PrimaryProjectPath ?? solution);
                return Resolve(info.PublishDirectory, directory);
            }
            catch
            {
                return "";
            }
        }

        /// <summary>Risolve la destinazione alternativa impostata nel profilo NetPublisher.</summary>
        public static string FromOverride(string solution, string path)
        {
            var value = (path ?? "").Trim();
            return value.StartsWith("(", StringComparison.Ordinal) ? "" :
                Resolve(value, Path.GetDirectoryName(solution ?? ""));
        }

        /// <summary>Restituisce un percorso assoluto a partire dalla cartella del progetto o della soluzione.</summary>
        private static string Resolve(string path, string baseDirectory)
        {
            if (string.IsNullOrWhiteSpace(path))
                return "";
            return Path.GetFullPath(Path.Combine(baseDirectory ?? "", path.Trim()));
        }
    }
}
