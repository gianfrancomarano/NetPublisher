using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NetPublisher.Models;
using NetPublisher.UI;

namespace NetPublisher.Services
{
    public static class PublishFilterService
    {
        public static void Apply(string publishDirectory, SolutionProfile profile, Action<string> log, ProcessProgress progress = null, int globalStart = 65, int globalEnd = 75)
        {
            if (string.IsNullOrWhiteSpace(publishDirectory) || !Directory.Exists(publishDirectory))
                throw new DirectoryNotFoundException("Cartella publish non trovata: " + publishDirectory);
            var includes = new List<string>();
            var excludes = NormalizePatterns(profile.Ftp != null ? profile.Ftp.ExcludePatterns : null);
            log?.Invoke("Applicazione filtri publish — include: " +
                (includes.Count == 0 ? "(tutti)" : string.Join(", ", includes)) +
                " | exclude: " +
                (excludes.Count == 0 ? "(nessuno)" : string.Join(", ", excludes)));
            var files = Directory.GetFiles(publishDirectory, "*", SearchOption.AllDirectories);
            progress?.BeginTransfer("Filtri", files.Length, globalStart, globalEnd);
            var removed = 0;
            foreach (var file in files)
            {
                var relative = GetRelativePath(publishDirectory, file).Replace('\\', '/');
                progress?.ReportFile(relative);
                var fileName = Path.GetFileName(file);
                var keep = true;
                if (includes.Count > 0)
                    keep = includes.Any(p => MatchGlob(relative, p) || MatchGlob(fileName, p));
                if (keep && excludes.Count > 0)
                {
                    if (excludes.Any(p => MatchGlob(relative, p) || MatchGlob(fileName, p)))
                        keep = false;
                }
                if (keep) continue;
                try
                {
                    File.SetAttributes(file, FileAttributes.Normal);
                    File.Delete(file);
                    removed++;
                    log?.Invoke("Escluso: " + relative);
                }
                catch (Exception ex)
                {
                    log?.Invoke("Impossibile escludere " + relative + ": " + ex.Message);
                }
            }
            RemoveEmptyDirectories(publishDirectory);
            progress?.EndTransfer("Filtri applicati (" + removed + " esclusi)");
            log?.Invoke("Filtri applicati. File rimossi: " + removed);
        }

        public static string[] ListPublishFiles(string publishDirectory)
        {
            return ListPublishFiles(publishDirectory, null);
        }

        /// <summary>Elenca file in publish e sottocartelle, applicando solo i pattern Escludi.</summary>
        public static string[] ListPublishFiles(string publishDirectory, IEnumerable<string> excludePatterns)
        {
            if (string.IsNullOrWhiteSpace(publishDirectory) || !Directory.Exists(publishDirectory))
                return new string[0];
            var excludes = NormalizePatterns(excludePatterns);
            return Directory.GetFiles(publishDirectory, "*", SearchOption.AllDirectories)
                .Where(f =>
                {
                    if (excludes.Count == 0) return true;
                    var relative = GetRelativePath(publishDirectory, f).Replace('\\', '/');
                    var name = Path.GetFileName(f);
                    return !excludes.Any(p => MatchGlob(relative, p) || MatchGlob(name, p));
                })
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        private static List<string> NormalizePatterns(IEnumerable<string> patterns)
        {
            if (patterns == null) return new List<string>();
            return patterns
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p.Trim().Replace('\\', '/'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        public static string GetRelativePath(string root, string fullPath)
        {
            var r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var f = Path.GetFullPath(fullPath);
            if (f.StartsWith(r, StringComparison.OrdinalIgnoreCase))
                return f.Substring(r.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return Path.GetFileName(fullPath);
        }

        public static bool MatchGlob(string path, string pattern)
        {
            if (string.IsNullOrEmpty(pattern)) return false;
            path = (path ?? "").Replace('\\', '/');
            pattern = pattern.Replace('\\', '/');
            var regex = "^" + Regex.Escape(pattern)
                .Replace(@"\*\*", "§§DOUBLE§§")
                .Replace(@"\*", "[^/]*")
                .Replace(@"\?", ".")
                .Replace("§§DOUBLE§§", ".*") + "$";
            return Regex.IsMatch(path, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        private static void RemoveEmptyDirectories(string root)
        {
            foreach (var dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories)
                .OrderByDescending(d => d.Length))
            {
                try
                {
                    if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
                        Directory.Delete(dir, false);
                }
                catch { /* ignore */ }
            }
        }
    }
}
