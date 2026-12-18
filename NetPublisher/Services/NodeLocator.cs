using System;
using System.Diagnostics;
using System.IO;

namespace NetPublisher.Services
{
    /// <summary>Trova node.exe: preferenza, Node di Visual Studio, PATH o Program Files.</summary>
    public static class NodeLocator
    {
        /// <summary>Percorso di node.exe. Vuoto se assente. Se la preferenza indica un file che non c'è, si ferma.</summary>
        public static string Resolve()
        {
            var preference = ReadPreference();
            if (preference.Length > 0)
            {
                if (File.Exists(preference))
                    return preference;
                throw new InvalidOperationException(
                    "Il percorso di node.exe in Preferenze → Programmi non esiste. Aprilo, indica il file giusto e riprova.");
            }

            var fromVisualStudio = FindVisualStudioNode();
            if (fromVisualStudio.Length > 0)
                return fromVisualStudio;

            var fromPath = TryWhere();
            if (fromPath.Length > 0)
                return fromPath;

            var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var candidates = new[]
            {
                Path.Combine(programFiles, "nodejs", "node.exe"),
                Path.Combine(programFilesX86, "nodejs", "node.exe")
            };
            for (var i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i]))
                    return candidates[i];
            }
            return "";
        }

        /// <summary>Percorso salvato in Preferenze → Programmi.</summary>
        private static string ReadPreference()
        {
            var store = PreferencesStore.Instance;
            if (store == null || store.Current == null)
                return "";
            return (store.Current.NodeExePath ?? "").Trim();
        }

        /// <summary>node.exe incluso in MSBuild di Visual Studio.</summary>
        private static string FindVisualStudioNode()
        {
            var vswhere = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Microsoft Visual Studio",
                "Installer",
                "vswhere.exe");
            if (!File.Exists(vswhere))
                return "";
            var install = ReadVsWhere(vswhere, "installationPath");
            if (install.Length == 0)
                return "";
            var node = Path.Combine(install, "MSBuild", "Microsoft", "VisualStudio", "NodeJs", "node.exe");
            if (File.Exists(node))
                return node;
            return "";
        }

        /// <summary>Legge una proprietà dell'installazione Visual Studio più recente.</summary>
        private static string ReadVsWhere(string vswhere, string propertyName)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = vswhere,
                    Arguments = "-latest -products * -requires Microsoft.Component.MSBuild -property " + propertyName,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                using (var process = Process.Start(psi))
                {
                    if (process == null)
                        return "";
                    var output = process.StandardOutput.ReadToEnd();
                    process.WaitForExit(8000);
                    if (process.ExitCode != 0 || string.IsNullOrWhiteSpace(output))
                        return "";
                    var lines = output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
                    for (var i = 0; i < lines.Length; i++)
                    {
                        var value = lines[i].Trim();
                        if (value.Length > 0)
                            return value;
                    }
                }
            }
            catch
            {
                return "";
            }
            return "";
        }

        /// <summary>Primo node.exe restituito da where.</summary>
        private static string TryWhere()
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "where.exe",
                    Arguments = "node",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    CreateNoWindow = true
                };
                using (var process = Process.Start(psi))
                {
                    if (process == null)
                        return "";
                    var line = process.StandardOutput.ReadLine();
                    process.WaitForExit(5000);
                    if (string.IsNullOrWhiteSpace(line))
                        return "";
                    var path = line.Trim();
                    if (File.Exists(path))
                        return path;
                }
            }
            catch
            {
            }
            return "";
        }
    }
}
