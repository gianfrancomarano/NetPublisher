using System;
using System.Diagnostics;
using System.IO;

namespace NetPublisher.Services
{
    public static class GitLocator
    {
        private static string _cached;

        public static string GetGitPath()
        {
            string overridePath = "";
            var store = PreferencesStore.Instance;
            if (store != null && store.Current != null && store.Current.GitExePath != null)
                overridePath = TrimAscii(store.Current.GitExePath);
            if (overridePath.Length > 0 && File.Exists(overridePath))
                return overridePath;
            if (!string.IsNullOrWhiteSpace(_cached) && File.Exists(_cached))
                return _cached;
            var fromPath = TryWhere();
            if (!string.IsNullOrWhiteSpace(fromPath))
                return _cached = fromPath;
            var candidates = new[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Git\cmd\git.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), @"Git\cmd\git.exe"),
                @"C:\Program Files\Git\cmd\git.exe",
                @"C:\Program Files (x86)\Git\cmd\git.exe"
            };
            foreach (var c in candidates)
            {
                if (File.Exists(c))
                    return _cached = c;
            }
            throw new FileNotFoundException(
                "git.exe non trovato. Installa Git for Windows oppure aggiungi git al PATH.");
        }

        /// <summary>Trim senza MemoryExtensions (LangVersion latest / System.Memory → ReadOnlySpan).</summary>
        private static string TrimAscii(string value)
        {
            if (value == null || value.Length == 0) return "";
            var start = 0;
            var end = value.Length - 1;
            while (start <= end && char.IsWhiteSpace(value[start])) start++;
            while (end >= start && char.IsWhiteSpace(value[end])) end--;
            if (start > end) return "";
            return value.Substring(start, end - start + 1);
        }

        private static string TryWhere()
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "where.exe",
                    Arguments = "git",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    if (p == null) return null;
                    var line = p.StandardOutput.ReadLine();
                    p.WaitForExit(5000);
                    if (!string.IsNullOrWhiteSpace(line))
                    {
                        var path = TrimAscii(line);
                        if (File.Exists(path))
                            return path;
                    }
                }
            }
            catch { /* ignore */ }
            return null;
        }
    }
}
