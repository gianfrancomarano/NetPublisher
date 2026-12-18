using System;
using System.IO;

namespace NetPublisher.Services
{
    public static class SolutionScanner
    {
        public static string GetSolutionName(string solutionPath)
        {
            if (string.IsNullOrWhiteSpace(solutionPath))
                throw new ArgumentException("Percorso soluzione non valido.", nameof(solutionPath));
            return Path.GetFileNameWithoutExtension(solutionPath);
        }

        public static void EnsureSolutionFile(string solutionPath)
        {
            if (string.IsNullOrWhiteSpace(solutionPath) || !File.Exists(solutionPath))
                throw new FileNotFoundException("File soluzione non trovato.", solutionPath);
            if (!string.Equals(Path.GetExtension(solutionPath), ".sln", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(Path.GetExtension(solutionPath), ".slnx", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Selezionare un file .sln o .slnx.");
        }

        public static string SanitizeFileName(string solutionName)
        {
            if (string.IsNullOrWhiteSpace(solutionName))
                return "profile";
            foreach (var c in Path.GetInvalidFileNameChars())
                solutionName = solutionName.Replace(c, '_');
            return solutionName.Trim();
        }
    }
}
