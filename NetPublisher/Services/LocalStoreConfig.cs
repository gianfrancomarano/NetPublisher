using System;
using System.IO;
using System.Text;
using System.Text.Json.Serialization;
using NetPublisher.Services.Json;

namespace NetPublisher.Services
{
    /// <summary>
    /// Opzione interna (non commerciale): se LocalStore.json esiste accanto all’exe, abilita «Pubblica OnLine».
    /// Non è nel progetto sorgente: va nella stessa cartella di NetPublisher.exe.
    /// </summary>
    public sealed class LocalStoreConfig
    {
        public const string FileName = "LocalStore.json";

        /// <summary>Comando completo con placeholder, es. path\SoftStorePublica.exe --profile={id} --db={db}</summary>
        [JsonPropertyName("command")]
        public string Command { get; set; } = "";

        public static string FilePath =>
            Path.Combine(ProfileStore.GetExecutableDirectory(), FileName);

        public static bool Exists() => File.Exists(FilePath);

        public static LocalStoreConfig TryLoad()
        {
            var path = FilePath;
            if (!File.Exists(path))
                return null;
            try
            {
                var json = File.ReadAllText(path);
                var loaded = NetPublisherJson.Deserialize<LocalStoreConfig>(json);
                if (loaded == null || string.IsNullOrWhiteSpace(loaded.Command))
                    return null;
                loaded.Command = loaded.Command.Trim();
                return loaded;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Espande placeholder e spezza eseguibile + argomenti.</summary>
        public bool TryBuildLaunch(SolutionProfileValues profile, string databasePath,
            out string executable, out string arguments, out string error)
        {
            executable = null;
            arguments = null;
            error = null;
            var raw = Expand(Command, profile, databasePath);
            if (string.IsNullOrWhiteSpace(raw))
            {
                error = "LocalStore.json: comando vuoto.";
                return false;
            }

            if (!TrySplitCommand(raw, out executable, out arguments))
            {
                error = "LocalStore.json: comando non valido.";
                return false;
            }

            if (!File.Exists(executable))
            {
                error = "Eseguibile non trovato: " + executable;
                return false;
            }

            return true;
        }

        private static string Expand(string command, SolutionProfileValues profile, string databasePath)
        {
            var id = profile?.ProfileId ?? "";
            var name = profile?.SolutionName ?? "";
            var path = profile?.SolutionPath ?? "";
            var code = profile?.ProductCode ?? "";
            var db = databasePath ?? "";
            var text = command ?? "";
            text = ReplaceIgnoreCase(text, "{id}", id);
            text = ReplaceIgnoreCase(text, "{name}", name);
            text = ReplaceIgnoreCase(text, "{path}", path);
            text = ReplaceIgnoreCase(text, "{codice}", code);
            text = ReplaceIgnoreCase(text, "{code}", code);
            text = ReplaceIgnoreCase(text, "{db}", db);
            return text;
        }

        private static string ReplaceIgnoreCase(string text, string find, string value)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(find))
                return text ?? "";
            var sb = new StringBuilder();
            var i = 0;
            while (i < text.Length)
            {
                var at = text.IndexOf(find, i, StringComparison.OrdinalIgnoreCase);
                if (at < 0)
                {
                    sb.Append(text, i, text.Length - i);
                    break;
                }
                sb.Append(text, i, at - i);
                sb.Append(value ?? "");
                i = at + find.Length;
            }
            return sb.ToString();
        }

        private static bool TrySplitCommand(string raw, out string executable, out string arguments)
        {
            executable = null;
            arguments = "";
            var text = raw.Trim();
            if (text.Length == 0)
                return false;

            if (text[0] == '"')
            {
                var end = text.IndexOf('"', 1);
                if (end <= 1)
                    return false;
                executable = text.Substring(1, end - 1);
                arguments = text.Substring(end + 1).Trim();
                return executable.Length > 0;
            }

            var space = text.IndexOf(' ');
            if (space < 0)
            {
                executable = text;
                return true;
            }

            executable = text.Substring(0, space);
            arguments = text.Substring(space + 1).Trim();
            return executable.Length > 0;
        }
    }

    /// <summary>Valori profilo usati per espandere LocalStore.json.</summary>
    public sealed class SolutionProfileValues
    {
        public string ProfileId { get; set; } = "";
        public string SolutionName { get; set; } = "";
        public string SolutionPath { get; set; } = "";
        public string ProductCode { get; set; } = "";
    }
}
