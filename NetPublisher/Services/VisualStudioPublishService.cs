using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NetPublisher.Models;

namespace NetPublisher.Services
{
    /// <summary>Pubblica il progetto della soluzione nella destinazione del profilo Visual Studio selezionato.</summary>
    public static class VisualStudioPublishService
    {
        /// <summary>Rende assoluto il percorso di pubblicazione, se è un path valido.</summary>
        public static string NormalizePublishDirectory(string path)
        {
            var dest = (path ?? "").Trim().Replace("\u200B", "");
            if (string.IsNullOrWhiteSpace(dest) || dest.StartsWith("(", StringComparison.Ordinal))
                return "";
            try
            {
                if (Path.IsPathRooted(dest))
                    return Path.GetFullPath(dest);
            }
            catch
            {
                return dest;
            }
            return dest;
        }

        /// <summary>Pubblica con il profilo Visual Studio e comunica la fase corrente alla barra di stato.</summary>
        public static async Task PublishDefaultProjectAsync(
            SolutionProfile profile,
            Action<string> log,
            CancellationToken cancellationToken,
            Action<int, string> reportProgress = null)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            var solutionPath = (profile.SolutionPath ?? "").Trim();
            if (solutionPath.Length == 0 || !File.Exists(solutionPath))
                throw new FileNotFoundException("File soluzione non trovato.", solutionPath);

            var savedProject = (profile.PublishProjectPath ?? "").Trim();
            var savedProfileName = (profile.PublishProfileName ?? "").Trim();
            var info = SolutionBuildDetector.Detect(
                solutionPath,
                savedProject.Length == 0 ? null : savedProject,
                savedProfileName.Length == 0 ? null : savedProfileName);

            var projectPath = (info.PrimaryProjectPath ?? "").Trim();
            if (projectPath.Length == 0 || !File.Exists(projectPath))
                throw new InvalidOperationException("Nessun progetto di pubblicazione per la soluzione selezionata.");

            var publishProfile = info.ActivePublishProfile;
            if (publishProfile == null || !File.Exists(publishProfile.FilePath))
                throw new InvalidOperationException("Il progetto di pubblicazione non ha un profilo Visual Studio (.pubxml).");
            if (savedProfileName.Length > 0 && !string.Equals(savedProfileName, publishProfile.Name, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Il profilo Visual Studio selezionato non è più disponibile.");
            if (!string.IsNullOrWhiteSpace(publishProfile.ProjectPath))
            {
                var profileProject = Path.GetFullPath(publishProfile.ProjectPath);
                var projectFull = Path.GetFullPath(projectPath);
                if (!string.Equals(profileProject, projectFull, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Il profilo Visual Studio non appartiene al progetto di pubblicazione.");
            }

            var method = (publishProfile.WebPublishMethod ?? "").Trim();
            if (method.Length > 0 && !string.Equals(method, "FileSystem", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Il profilo Visual Studio non pubblica su una cartella locale.");

            var publishDir = RequireLocalPublishFolder(publishProfile.PublishUrl, projectPath, solutionPath);
            var configuration = (publishProfile.Configuration ?? "").Trim();
            var platform = NormalizePlatform(publishProfile.Platform);
            log?.Invoke("Pubblicazione: " + projectPath);
            log?.Invoke("Profilo Visual Studio: " + publishProfile.FilePath);
            if (configuration.Length > 0)
                log?.Invoke("Configurazione: " + configuration);
            if (platform.Length > 0)
                log?.Invoke("Piattaforma: " + platform);
            log?.Invoke("Cartella: " + publishDir);
            var nodePath = ResolveNodePath(log);
            var nodeEnvironment = CreateNodeEnvironment(nodePath);
            var projectName = Path.GetFileNameWithoutExtension(projectPath);
            reportProgress?.Invoke(33, "Pubblicazione in corso: " + projectName);

            ProcessResult result;
            if (info.IsSdkStyle)
            {
                result = await RunSdkPublishAsync(
                    projectPath, publishProfile.FilePath, publishDir, configuration, platform, nodeEnvironment, log, cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (info.IsClassicWebApplication)
            {
                result = await RunClassicWebPublishAsync(
                    projectPath, publishProfile.FilePath, publishDir, configuration, platform, nodeEnvironment, log, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                throw new InvalidOperationException(
                    "Questo progetto non si pubblica con il profilo cartella di Visual Studio.");
            }

            if (result == null || !result.Success)
            {
                var output = result == null ? "" : result.Output;
                if (PublishFailedForMissingNode(output))
                    throw new InvalidOperationException(NodePreferenceMessage);
                var code = result == null ? -1 : result.ExitCode;
                throw new InvalidOperationException("Pubblicazione non riuscita (codice " + code + ").");
            }
            reportProgress?.Invoke(67, "Verifica della cartella pubblicata: " + projectName);
            if (!Directory.Exists(publishDir))
                throw new InvalidOperationException("La pubblicazione non ha creato la cartella del profilo Visual Studio.");
            reportProgress?.Invoke(100, "Pubblicazione completata: " + projectName);
        }

        /// <summary>Valida e restituisce la cartella locale del profilo in forma assoluta, senza separatore finale.</summary>
        private static string RequireLocalPublishFolder(string rawPath, string projectPath, string solutionPath)
        {
            var raw = (rawPath ?? "").Trim();
            if (raw.Length == 0)
                throw new InvalidOperationException("Il profilo Visual Studio non indica la cartella di pubblicazione.");
            if (raw.IndexOf("://", StringComparison.Ordinal) >= 0)
                throw new InvalidOperationException("Il profilo Visual Studio non indica una cartella locale.");

            string full;
            try
            {
                if (Path.IsPathRooted(raw))
                    full = Path.GetFullPath(raw);
                else
                {
                    var baseDir = Path.GetDirectoryName(projectPath) ?? "";
                    full = Path.GetFullPath(Path.Combine(baseDir, raw));
                }
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Cartella di pubblicazione del profilo non valida.", ex);
            }

            var root = Path.GetPathRoot(full) ?? "";
            var trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var rootTrimmed = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (rootTrimmed.Length == 0 || string.Equals(trimmed, rootTrimmed, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("La cartella di pubblicazione del profilo non è utilizzabile.");

            var solutionDir = Path.GetDirectoryName(solutionPath) ?? "";
            var projectDir = Path.GetDirectoryName(projectPath) ?? "";
            if (IsSameOrParentOf(full, solutionDir) || IsSameOrParentOf(full, projectDir))
                throw new InvalidOperationException("La cartella di pubblicazione del profilo contiene i sorgenti della soluzione.");
            return trimmed;
        }

        /// <summary>Vero se il percorso è la cartella indicata o una sua sottocartella.</summary>
        private static bool IsSameOrParentOf(string parent, string child)
        {
            if (string.IsNullOrWhiteSpace(parent) || string.IsNullOrWhiteSpace(child)) return false;
            string parentFull;
            string childFull;
            try
            {
                parentFull = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                childFull = Path.GetFullPath(child).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                return false;
            }
            if (string.Equals(parentFull, childFull, StringComparison.OrdinalIgnoreCase)) return true;
            var prefix = parentFull + Path.DirectorySeparatorChar;
            return childFull.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Any CPU del .pubxml diventa AnyCPU, come in MSBuild.</summary>
        private static string NormalizePlatform(string platform)
        {
            var value = (platform ?? "").Trim();
            if (value.Length == 0) return "";
            if (string.Equals(value, "Any CPU", StringComparison.OrdinalIgnoreCase))
                return "AnyCPU";
            return value;
        }

        /// <summary>Pubblica il progetto SDK con il file del profilo Visual Studio selezionato.</summary>
        private static async Task<ProcessResult> RunSdkPublishAsync(
            string projectPath,
            string profileFile,
            string publishDir,
            string configuration,
            string platform,
            IDictionary<string, string> nodeEnvironment,
            Action<string> log,
            CancellationToken cancellationToken)
        {
            var msbuild = await TryGetVsMsBuildAsync(cancellationToken).ConfigureAwait(false);
            if (msbuild.Length > 0)
            {
                log?.Invoke("Motore: MSBuild di Visual Studio");
                var versionText = await ReadVsWherePropertyAsync("installationVersion", cancellationToken).ConfigureAwait(false);
                var args = new StringBuilder();
                args.Append(Quote(projectPath)).Append(" /nologo /v:minimal /restore /t:Publish");
                AppendProperty(args, "PublishProfile", Path.GetFileNameWithoutExtension(profileFile));
                AppendProperty(args, "PublishProfileFullPath", profileFile);
                AppendProperty(args, "ProjectToOverrideProjectExtensionsPath", projectPath);
                AppendProperty(args, "PublishDir", publishDir);
                AppendProperty(args, "Configuration", configuration);
                AppendProperty(args, "Platform", platform);
                AppendProperty(args, "VisualStudioVersion", ToVisualStudioVersion(versionText));
                var projectDir = Path.GetDirectoryName(projectPath) ?? "";
                return await ProcessRunner.RunAsync(
                    msbuild, args.ToString(), projectDir, log, nodeEnvironment, cancellationToken)
                    .ConfigureAwait(false);
            }

            log?.Invoke("Visual Studio non trovato: uso dotnet publish.");
            return await RunDotnetPublishAsync(
                projectPath, profileFile, publishDir, configuration, platform, nodeEnvironment, log, cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>Pubblica con dotnet importando il file esatto del profilo selezionato.</summary>
        private static async Task<ProcessResult> RunDotnetPublishAsync(
            string projectPath,
            string profileFile,
            string publishDir,
            string configuration,
            string platform,
            IDictionary<string, string> nodeEnvironment,
            Action<string> log,
            CancellationToken cancellationToken)
        {
            var args = new StringBuilder();
            args.Append("publish ").Append(Quote(projectPath)).Append(" --nologo --verbosity minimal");
            AppendProperty(args, "PublishProfile", Path.GetFileNameWithoutExtension(profileFile));
            AppendProperty(args, "PublishProfileFullPath", profileFile);
            AppendProperty(args, "ProjectToOverrideProjectExtensionsPath", projectPath);
            AppendProperty(args, "PublishDir", publishDir);
            AppendProperty(args, "Configuration", configuration);
            AppendProperty(args, "Platform", platform);
            var projectDir = Path.GetDirectoryName(projectPath) ?? "";
            try
            {
                return await ProcessRunner.RunAsync(
                    "dotnet", args.ToString(), projectDir, log, nodeEnvironment, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Win32Exception)
            {
                throw new InvalidOperationException("dotnet non è disponibile. La pubblicazione non è stata avviata.");
            }
        }

        /// <summary>Pubblica il sito .NET Framework con il file del profilo Visual Studio selezionato.</summary>
        private static async Task<ProcessResult> RunClassicWebPublishAsync(
            string projectPath,
            string profileFile,
            string publishDir,
            string configuration,
            string platform,
            IDictionary<string, string> nodeEnvironment,
            Action<string> log,
            CancellationToken cancellationToken)
        {
            var msbuild = await TryGetVsMsBuildAsync(cancellationToken).ConfigureAwait(false);
            var versionText = await ReadVsWherePropertyAsync("installationVersion", cancellationToken).ConfigureAwait(false);
            if (msbuild.Length == 0)
                throw new InvalidOperationException("MSBuild di Visual Studio non trovato. La pubblicazione del sito non è stata avviata.");

            var args = new StringBuilder();
            args.Append(Quote(projectPath)).Append(" /nologo /v:minimal /p:DeployOnBuild=true");
            AppendProperty(args, "PublishProfile", profileFile);
            AppendProperty(args, "PublishUrl", publishDir);
            AppendProperty(args, "Configuration", configuration);
            AppendProperty(args, "Platform", platform);
            AppendProperty(args, "VisualStudioVersion", ToVisualStudioVersion(versionText));
            var projectDir = Path.GetDirectoryName(projectPath) ?? "";
            return await ProcessRunner.RunAsync(
                msbuild, args.ToString(), projectDir, log, nodeEnvironment, cancellationToken)
                .ConfigureAwait(false);
        }

        private const string NodePreferenceMessage =
            "node.exe non trovato. Apri Preferenze → Programmi, indica il percorso di node.exe e riprova.";

        /// <summary>Percorso di node.exe. Se manca, chiede di impostarlo in Preferenze.</summary>
        private static string ResolveNodePath(Action<string> log)
        {
            var path = NodeLocator.Resolve();
            if (path.Length == 0)
                throw new InvalidOperationException(NodePreferenceMessage);
            log?.Invoke("Node: " + path);
            return path;
        }

        /// <summary>Vero se il log di MSBuild dice che node non è un comando.</summary>
        private static bool PublishFailedForMissingNode(string output)
        {
            if (string.IsNullOrWhiteSpace(output))
                return false;
            if (output.IndexOf("node", StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            if (output.IndexOf("9009", StringComparison.Ordinal) >= 0)
                return true;
            if (output.IndexOf("non è riconosciuto", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            if (output.IndexOf("is not recognized", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            return output.IndexOf("MSB3073", StringComparison.Ordinal) >= 0;
        }

        /// <summary>Rende Node disponibile al processo e permette al profilo di definirne il percorso.</summary>
        private static IDictionary<string, string> CreateNodeEnvironment(string nodePath)
        {
            if (string.IsNullOrWhiteSpace(nodePath))
                return null;
            var directory = Path.GetDirectoryName(nodePath);
            if (string.IsNullOrWhiteSpace(directory))
                return null;
            var current = Environment.GetEnvironmentVariable("PATH") ?? "";
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                { "PATH", directory + Path.PathSeparator + current },
                { "NodePubblicazione", nodePath }
            };
        }

        /// <summary>MSBuild.exe di Visual Studio, oppure vuoto se non è installato.</summary>
        private static async Task<string> TryGetVsMsBuildAsync(CancellationToken cancellationToken)
        {
            var installPath = await ReadVsWherePropertyAsync("installationPath", cancellationToken).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(installPath))
                return "";
            var msbuild = Path.Combine(installPath.Trim(), "MSBuild", "Current", "Bin", "MSBuild.exe");
            if (!File.Exists(msbuild))
                return "";
            return msbuild;
        }

        /// <summary>Legge una proprietà dell'installazione Visual Studio più recente.</summary>
        private static async Task<string> ReadVsWherePropertyAsync(string propertyName, CancellationToken cancellationToken)
        {
            var vswhere = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                "Microsoft Visual Studio",
                "Installer",
                "vswhere.exe");
            if (!File.Exists(vswhere)) return "";
            var args = "-latest -products * -requires Microsoft.Component.MSBuild -property " + propertyName;
            ProcessResult result;
            try
            {
                result = await ProcessRunner.RunAsync(
                    vswhere,
                    args,
                    Path.GetDirectoryName(vswhere),
                    null,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Win32Exception)
            {
                return "";
            }
            if (result == null || !result.Success || string.IsNullOrWhiteSpace(result.Output))
                return "";
            var lines = result.Output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < lines.Length; i++)
            {
                var value = lines[i].Trim();
                if (value.Length > 0) return value;
            }
            return "";
        }

        /// <summary>Ricava 17.0 o 18.0 dalla versione di installazione.</summary>
        private static string ToVisualStudioVersion(string installationVersion)
        {
            var text = (installationVersion ?? "").Trim();
            var dot = text.IndexOf('.');
            if (dot <= 0) return "";
            var majorText = text.Substring(0, dot);
            int major;
            if (!int.TryParse(majorText, out major) || major < 15) return "";
            return majorText + ".0";
        }

        private static void AppendProperty(StringBuilder args, string name, string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            args.Append(" /p:").Append(name).Append('=');
            if (value.IndexOf(' ') >= 0 || value.IndexOf('"') >= 0)
                args.Append(Quote(value));
            else
                args.Append(value);
        }

        private static string Quote(string value)
        {
            return "\"" + (value ?? "").Replace("\"", "\\\"") + "\"";
        }
    }
}
