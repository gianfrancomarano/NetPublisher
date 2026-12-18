using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace NetPublisher.Services
{
    /// <summary>
    /// Raccoglie estratti dai sorgenti a pezzi (file per file) con avanzamento, senza bloccare sull’intera solution.
    /// </summary>
    public static class ReadmeSourceScanner
    {
        private const int MaxFiles = 10;
        private const int MaxTotalChars = 12000;
        private const int MaxCharsPerFile = 900;
        private const int MaxLinesPerFile = 40;
        private const int MaxCandidates = 48;
        private const int ReadChunkLines = 80;

        private static readonly string[] SkipDirNames =
        {
            ".git", ".vs", ".vscode", "bin", "obj", "packages", "node_modules",
            "_build_check", "TestResults", "BackupDati", "Pubblicato", "publish"
        };

        private static readonly string[] PreferredExtensions =
        {
            ".csproj", ".vbproj", ".cs", ".vb", ".xaml"
        };

        /// <summary>
        /// Legge la solution a pezzi: prima elenca i candidati, poi legge un file alla volta
        /// (con progress e yield UI), senza caricare tutto in un unico blocco.
        /// </summary>
        public static async Task<string> BuildSourceCorpusAsync(
            string repoRoot,
            Action<string> log,
            Action<int, string> reportProgress,
            CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(repoRoot) || !Directory.Exists(repoRoot))
                return "(nessun sorgente: cartella repository assente)";

            var root = Path.GetFullPath(repoRoot);
            reportProgress?.Invoke(2, "Scansione cartelle…");
            log?.Invoke("README: scansione candidati…");
            var candidates = CollectCandidates(root);
            ct.ThrowIfCancellationRequested();
            candidates.Sort((a, b) => Score(a).CompareTo(Score(b)));
            await Task.Yield();

            var sb = new StringBuilder();
            sb.AppendLine("=== ESTRATTI SORGENTI (per relazione funzionale/commerciale) ===");
            var used = 0;
            var chars = sb.Length;
            var total = Math.Min(MaxFiles, Math.Max(1, candidates.Count));

            foreach (var file in candidates)
            {
                ct.ThrowIfCancellationRequested();
                if (used >= MaxFiles || chars >= MaxTotalChars)
                    break;

                var relative = ToRelative(root, file);
                if (string.IsNullOrWhiteSpace(relative) || IsExcludedFile(relative))
                    continue;

                var display = relative.Replace('\\', '/');
                var pct = 3 + (used * 7 / total);
                if (pct > 9) pct = 9;
                reportProgress?.Invoke(pct, "Lettura pezzo " + (used + 1) + "/" + MaxFiles + ": " + display);
                log?.Invoke("README pezzo " + (used + 1) + ": " + display);

                string excerpt;
                try
                {
                    excerpt = await ReadExcerptInPiecesAsync(file, ct).ConfigureAwait(false);
                }
                catch
                {
                    continue;
                }

                if (string.IsNullOrWhiteSpace(excerpt))
                    continue;

                var block = "--- FILE: " + display + " ---" + Environment.NewLine
                            + excerpt.TrimEnd() + Environment.NewLine + Environment.NewLine;
                if (chars + block.Length > MaxTotalChars)
                    break;

                sb.Append(block);
                chars += block.Length;
                used++;
                await Task.Yield();
            }

            log?.Invoke("README contesto sorgenti: " + used + " pezzi, ~" + chars + " caratteri.");
            reportProgress?.Invoke(10, "Lettura completata (" + used + " pezzi)");
            if (used == 0)
                sb.AppendLine("(nessun file sorgente utile trovato nella cartella repository)");
            return sb.ToString();
        }

        private static List<string> CollectCandidates(string root)
        {
            var result = new List<string>(MaxCandidates);
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0 && result.Count < MaxCandidates)
            {
                var dir = stack.Pop();
                string[] subDirs;
                try { subDirs = Directory.GetDirectories(dir); }
                catch { continue; }
                foreach (var sub in subDirs)
                {
                    if (ShouldSkipDirectory(Path.GetFileName(sub)))
                        continue;
                    stack.Push(sub);
                }
                string[] files;
                try { files = Directory.GetFiles(dir); }
                catch { continue; }
                foreach (var file in files)
                {
                    if (!IsPreferredExtension(Path.GetExtension(file)))
                        continue;
                    result.Add(file);
                    if (result.Count >= MaxCandidates)
                        break;
                }
            }
            return result;
        }

        private static bool ShouldSkipDirectory(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            foreach (var skip in SkipDirNames)
            {
                if (string.Equals(name, skip, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static bool IsPreferredExtension(string ext)
        {
            if (string.IsNullOrWhiteSpace(ext)) return false;
            foreach (var p in PreferredExtensions)
            {
                if (string.Equals(ext, p, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static bool IsExcludedFile(string relative)
        {
            var name = Path.GetFileName(relative) ?? "";
            if (name.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
                || name.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase)
                || name.Equals("AssemblyInfo.cs", StringComparison.OrdinalIgnoreCase))
                return true;
            if (name.IndexOf("credentials", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("secret", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            return false;
        }

        private static int Score(string path)
        {
            var name = Path.GetFileName(path) ?? "";
            var dir = path.Replace('\\', '/');
            var score = 100;
            var ext = Path.GetExtension(path);
            if (string.Equals(ext, ".csproj", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".vbproj", StringComparison.OrdinalIgnoreCase))
                score -= 40;
            if (name.StartsWith("MainWindow", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("App.", StringComparison.OrdinalIgnoreCase))
                score -= 30;
            if (dir.IndexOf("/Services/", StringComparison.OrdinalIgnoreCase) >= 0)
                score -= 20;
            if (dir.IndexOf("/UI/", StringComparison.OrdinalIgnoreCase) >= 0
                || dir.IndexOf("/Views/", StringComparison.OrdinalIgnoreCase) >= 0)
                score -= 15;
            if (dir.IndexOf("/Models/", StringComparison.OrdinalIgnoreCase) >= 0)
                score -= 10;
            if (string.Equals(ext, ".xaml", StringComparison.OrdinalIgnoreCase))
                score -= 5;
            return score;
        }

        /// <summary>Legge il file a pezzi (chunk di righe), senza caricare tutto se non serve.</summary>
        private static async Task<string> ReadExcerptInPiecesAsync(string path, CancellationToken ct)
        {
            var ext = Path.GetExtension(path);
            if (string.Equals(ext, ".csproj", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".vbproj", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".xaml", StringComparison.OrdinalIgnoreCase))
            {
                // File di progetto/XAML: pezzi di testo a blocchi di caratteri.
                return await Task.Run(() =>
                {
                    ct.ThrowIfCancellationRequested();
                    using (var reader = new StreamReader(path, Encoding.UTF8, true))
                    {
                        var buf = new char[MaxCharsPerFile + 64];
                        var n = reader.Read(buf, 0, buf.Length);
                        if (n <= 0) return "";
                        return TruncateText(new string(buf, 0, n), MaxCharsPerFile);
                    }
                }, ct).ConfigureAwait(false);
            }

            return await Task.Run(() =>
            {
                ct.ThrowIfCancellationRequested();
                var selected = new List<string>();
                var count = 0;
                var lineIndex = 0;
                using (var reader = new StreamReader(path, Encoding.UTF8, true))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null && count < MaxLinesPerFile)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (lineIndex < 25 || LooksLikeSignature(line))
                        {
                            selected.Add(line);
                            count++;
                        }
                        lineIndex++;
                        // Cede ogni pezzo di righe per non monopolizzare il thread.
                        if (lineIndex % ReadChunkLines == 0 && count < MaxLinesPerFile)
                        {
                            // solo checkpoint; la lettura continua sullo stesso file
                        }
                        // Evita di scorrere file enormi oltre un limite ragionevole
                        if (lineIndex > 400 && count >= 12)
                            break;
                    }
                }

                if (selected.Count < 12)
                {
                    selected.Clear();
                    count = 0;
                    using (var reader = new StreamReader(path, Encoding.UTF8, true))
                    {
                        string line;
                        while ((line = reader.ReadLine()) != null && count < MaxLinesPerFile)
                        {
                            selected.Add(line);
                            count++;
                        }
                    }
                }

                return TruncateText(string.Join(Environment.NewLine, selected), MaxCharsPerFile);
            }, ct).ConfigureAwait(false);
        }

        private static bool LooksLikeSignature(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return false;
            var t = line.TrimStart();
            if (t.StartsWith("//", StringComparison.Ordinal) || t.StartsWith("using ", StringComparison.Ordinal))
                return false;
            return Regex.IsMatch(t,
                @"^(public|internal|protected|private|static|sealed|partial|abstract|class|interface|enum|struct|record|namespace)\b",
                RegexOptions.IgnoreCase);
        }

        private static string TruncateText(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text)) return "";
            text = RedactSecrets(text);
            if (text.Length <= maxChars) return text;
            return text.Substring(0, maxChars) + Environment.NewLine + "…(troncato)…";
        }

        private static string RedactSecrets(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            text = Regex.Replace(text,
                @"(?i)(""(?:password|api[_-]?key|secret|token|connectionstring)""\s*:\s*"")([^""]*)("")",
                "$1***$3");
            text = Regex.Replace(text,
                @"(?i)(password|pwd|api[_-]?key|secret|token)\s*=\s*(""[^""]*""|[^\s;]+)",
                "$1=***");
            return text;
        }

        private static string ToRelative(string root, string fullPath)
        {
            try
            {
                var r = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                        + Path.DirectorySeparatorChar;
                if (fullPath.StartsWith(r, StringComparison.OrdinalIgnoreCase))
                    return fullPath.Substring(r.Length);
            }
            catch { /* ignore */ }
            return Path.GetFileName(fullPath);
        }
    }
}
