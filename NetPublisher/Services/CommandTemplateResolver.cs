using System;
using System.Collections.Generic;
using System.Text;

namespace NetPublisher.Services
{
    /// <summary>Sostituzione placeholder {name} nei template comandi delle preferenze.</summary>
    public static class CommandTemplateResolver
    {
        public static Dictionary<string, string> Dict(params string[] keyValues)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (keyValues == null) return map;
            for (var i = 0; i + 1 < keyValues.Length; i += 2)
            {
                var key = keyValues[i] ?? "";
                if (key.Length == 0) continue;
                map[key] = keyValues[i + 1] ?? "";
            }
            return map;
        }

        public static string Quote(string value)
        {
            if (string.IsNullOrEmpty(value)) return "\"\"";
            if (value.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
                return value;
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        public static string Resolve(string template, IDictionary<string, string> values)
        {
            if (string.IsNullOrEmpty(template)) return "";
            if (values == null || values.Count == 0) return template;
            var sb = new StringBuilder(template);
            foreach (var kv in values)
            {
                if (string.IsNullOrEmpty(kv.Key)) continue;
                sb.Replace("{" + kv.Key + "}", kv.Value ?? "");
            }
            return sb.ToString();
        }
    }
}
