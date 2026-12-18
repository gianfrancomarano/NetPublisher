using System;
using System.IO;

namespace NetPublisher.Services
{
    /// <summary>Riconosce il percorso del progetto NetPublisher salvato prima della riorganizzazione.</summary>
    internal static class NetPublisherProjectPath
    {
        /// <summary>Aggiorna il vecchio percorso del progetto host quando la nuova posizione esiste.</summary>
        public static string Resolve(string solutionPath, string projectPath)
        {
            if (string.IsNullOrWhiteSpace(solutionPath) || string.IsNullOrWhiteSpace(projectPath) ||
                !string.Equals(Path.GetFileName(solutionPath), "NetPublisher.slnx", StringComparison.OrdinalIgnoreCase))
                return projectPath;

            var directory = Path.GetDirectoryName(Path.GetFullPath(solutionPath));
            const string projectFileName = "NetPublisher.csproj";
            var savedPath = Path.GetFullPath(Path.Combine(directory, projectPath.Trim()));
            if (!string.Equals(savedPath, Path.Combine(directory, projectFileName), StringComparison.OrdinalIgnoreCase))
                return projectPath;

            var movedPath = Path.Combine(directory, "NetPublisher", projectFileName);
            return File.Exists(movedPath) ? movedPath : projectPath;
        }
    }
}
