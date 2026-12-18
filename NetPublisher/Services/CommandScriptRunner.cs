using System;
using System.Collections.Generic;
using System.IO;

namespace NetPublisher.Services
{
    /// <summary>
    /// Parsing script comandi (stile CMD): una riga = argomenti CLI.
    /// Nessuna shell: prefissi opzionali «git » / «vpk » vengono tolti.
    /// </summary>
    public static class CommandScriptRunner
    {
        public static IList<string> ParseLines(string script)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(script)) return list;
            using (var reader = new StringReader(script))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line.Length == 0) continue;
                    if (line[0] == '#') continue;
                    line = StripToolPrefix(line);
                    if (line.Length > 0)
                        list.Add(line);
                }
            }
            return list;
        }

        /// <summary>Prima riga utile (es. template vpk pack).</summary>
        public static string FirstLine(string script)
        {
            var lines = ParseLines(script);
            return lines.Count > 0 ? lines[0] : "";
        }

        private static string StripToolPrefix(string line)
        {
            if (StartsWithToken(line, "git"))
                return line.Substring(3).TrimStart();
            if (StartsWithToken(line, "vpk"))
                return line.Substring(3).TrimStart();
            return line;
        }

        private static bool StartsWithToken(string line, string token)
        {
            if (line == null || token == null) return false;
            if (line.Length < token.Length + 1) return false;
            if (!line.StartsWith(token, StringComparison.OrdinalIgnoreCase)) return false;
            var next = line[token.Length];
            return next == ' ' || next == '\t';
        }
    }
}
