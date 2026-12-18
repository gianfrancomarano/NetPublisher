using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace NetPublisher.Services
{
    public enum BuildEngineKind
    {
        Dotnet,
        MsBuild
    }

    public sealed class PublishProfileInfo
    {
        public string Name { get; set; }
        public string FilePath { get; set; }
        public string PublishUrl { get; set; }
        public string WebPublishMethod { get; set; }
        public string Configuration { get; set; }
        public string Platform { get; set; }
        public string ProjectPath { get; set; }
        /// <summary>RuntimeIdentifier dal .pubxml (sola lettura); vuoto se assente.</summary>
        public string RuntimeIdentifier { get; set; }
    }

    public sealed class SolutionBuildInfo
    {
        public string TargetFramework { get; set; }
        public BuildEngineKind Engine { get; set; }
        /// <summary>Il progetto di pubblicazione attivo è un sito web (SDK Core o Framework classico).</summary>
        public bool IsWebApplication { get; set; }
        /// <summary>Progetto di pubblicazione attivo = Microsoft.NET.Sdk.Web / Blazor (ASP.NET Core).</summary>
        public bool IsSdkWeb { get; set; }
        /// <summary>Progetto di pubblicazione attivo = web ASP.NET Framework (WPP / WebApplication.targets).</summary>
        public bool IsClassicWebApplication { get; set; }
        /// <summary>Progetto di pubblicazione attivo con attributo Sdk= (stile SDK).</summary>
        public bool IsSdkStyle { get; set; }
        /// <summary>Target MSBuild di publish per il progetto attivo: Publish oppure WebPublish.</summary>
        public string PublishMsBuildTarget { get; set; } = "Publish";
        public string PrimaryProjectPath { get; set; }
        public List<string> ProjectPaths { get; set; } = new List<string>();
        public bool HasTestProjects { get; set; }
        public string Configuration { get; set; } = "Release";
        public List<PublishProfileInfo> PublishProfiles { get; set; } = new List<PublishProfileInfo>();
        public PublishProfileInfo ActivePublishProfile { get; set; }

        public string PublishDirectory
        {
            get
            {
                if (ActivePublishProfile != null && !string.IsNullOrWhiteSpace(ActivePublishProfile.PublishUrl))
                    return ActivePublishProfile.PublishUrl.Trim();
                return "";
            }
        }

        public string FormatSummary()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Parametri letti dalla solution (non salvati nel profilo JSON)");
            sb.AppendLine("────────────────────────────────────────");
            sb.AppendLine("Motore:           " + Engine);
            sb.AppendLine("Framework:        " + (string.IsNullOrWhiteSpace(TargetFramework) ? "(n/d)" : TargetFramework));
            sb.AppendLine("Configuration:    " + (Configuration ?? "Release"));
            sb.AppendLine("Web Application:  " + (IsWebApplication ? "sì" : "no"));
            sb.AppendLine("SDK Web (Core):   " + (IsSdkWeb ? "sì" : "no"));
            sb.AppendLine("Web classico:     " + (IsClassicWebApplication ? "sì" : "no"));
            sb.AppendLine("SDK style:        " + (IsSdkStyle ? "sì" : "no"));
            sb.AppendLine("Target publish:   " + (string.IsNullOrWhiteSpace(PublishMsBuildTarget) ? "Publish" : PublishMsBuildTarget));
            sb.AppendLine("Progetti:         " + ProjectPaths.Count + (HasTestProjects ? " (con test)" : " (senza progetti test)"));
            if (!string.IsNullOrWhiteSpace(PrimaryProjectPath))
                sb.AppendLine("Progetto primario:" + Environment.NewLine + "  " + PrimaryProjectPath);
            if (PublishProfiles.Count == 0)
            {
                sb.AppendLine("Profili publish:  (nessun .pubxml — usare publish della solution se presente)");
            }
            else
            {
                sb.AppendLine("Profili publish:  " + PublishProfiles.Count);
                foreach (var p in PublishProfiles)
                {
                    var mark = ActivePublishProfile != null && string.Equals(p.Name, ActivePublishProfile.Name, StringComparison.OrdinalIgnoreCase)
                        ? " [ATTIVO]" : "";
                    sb.AppendLine("  • " + p.Name + mark);
                    if (!string.IsNullOrWhiteSpace(p.ProjectPath))
                        sb.AppendLine("      Progetto: " + Path.GetFileName(p.ProjectPath));
                    if (!string.IsNullOrWhiteSpace(p.WebPublishMethod))
                        sb.AppendLine("      Metodo:  " + p.WebPublishMethod);
                    if (!string.IsNullOrWhiteSpace(p.Configuration))
                        sb.AppendLine("      Config:  " + p.Configuration);
                    if (!string.IsNullOrWhiteSpace(p.PublishUrl))
                        sb.AppendLine("      Url:     " + p.PublishUrl);
                }
            }
            var dest = PublishDirectory;
            sb.AppendLine("Destinazione locale publish:");
            sb.AppendLine("  " + (string.IsNullOrWhiteSpace(dest) ? "(definita dal profilo publish / default progetto)" : dest));
            sb.AppendLine();
            sb.AppendLine("La pubblicazione è configurata in Visual Studio (.pubxml / impostazioni progetto).");
            sb.AppendLine("NetPublisher non impone formato di output (installer, zip, single-file).");
            sb.AppendLine();
            sb.AppendLine("Modifica questi valori nella solution (csproj / vbproj / PublishProfiles), poi Ricarica.");
            return sb.ToString();
        }
    }

    public static class SolutionBuildDetector
    {
        private static readonly Regex SlnProjectRegex = new Regex(
            @"^Project\(""[^""]+""\)\s*=\s*""[^""]+"",\s*""([^""]+\.(?:csproj|vbproj))"",",
            RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.Multiline);

        public static bool IsSupportedProjectFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            var ext = Path.GetExtension(path);
            return string.Equals(ext, ".csproj", StringComparison.OrdinalIgnoreCase)
                || string.Equals(ext, ".vbproj", StringComparison.OrdinalIgnoreCase);
        }

        public static SolutionBuildInfo Detect(string solutionPath)
        {
            return Detect(solutionPath, null, null);
        }

        public static SolutionBuildInfo Detect(string solutionPath, string publishProjectPathOverride)
        {
            return Detect(solutionPath, publishProjectPathOverride, null);
        }

        public static SolutionBuildInfo Detect(string solutionPath, string publishProjectPathOverride, string publishProfileNameOverride)
        {
            SolutionScanner.EnsureSolutionFile(solutionPath);
            var solutionDir = Path.GetDirectoryName(solutionPath) ?? "";
            var projects = ListProjectPaths(solutionPath, solutionDir);
            var info = new SolutionBuildInfo { ProjectPaths = projects };
            if (projects.Count == 0)
            {
                info.TargetFramework = "";
                info.Engine = BuildEngineKind.Dotnet;
                return info;
            }

            string bestTfm = null;
            var bestScore = -1;
            string primary = null;
            var anyClassic = false;
            var solutionName = Path.GetFileNameWithoutExtension(solutionPath) ?? "";
            var allProfiles = new List<PublishProfileInfo>();

            foreach (var proj in projects)
            {
                if (!File.Exists(proj)) continue;
                var name = Path.GetFileNameWithoutExtension(proj) ?? "";
                if (name.IndexOf("test", StringComparison.OrdinalIgnoreCase) >= 0)
                    info.HasTestProjects = true;

                var meta = ReadProjectMeta(proj);
                if (!meta.IsSdk) anyClassic = true;
                var profiles = LoadPublishProfiles(proj);
                allProfiles.AddRange(profiles);

                var score = ScoreProject(meta, name, solutionName, profiles.Count > 0);
                var tfm = meta.Frameworks.FirstOrDefault();
                if (score > bestScore)
                {
                    bestScore = score;
                    bestTfm = tfm ?? bestTfm;
                    primary = proj;
                }
                else if (primary == null)
                    primary = proj;
            }

            primary = ResolvePrimaryProject(projects, primary, publishProjectPathOverride);
            info.PrimaryProjectPath = primary;
            info.TargetFramework = bestTfm ?? "";
            if (anyClassic)
                info.Engine = BuildEngineKind.MsBuild;
            else
                info.Engine = BuildEngineKind.Dotnet;

            if (!string.IsNullOrWhiteSpace(primary) && File.Exists(primary))
            {
                var fromPrimary = allProfiles.Where(p =>
                    string.Equals(p.ProjectPath, primary, StringComparison.OrdinalIgnoreCase)).ToList();
                // Csproj scelto da Explorer fuori dalla lista solution: carica i suoi .pubxml.
                if (fromPrimary.Count == 0)
                {
                    fromPrimary = LoadPublishProfiles(primary);
                    allProfiles.AddRange(fromPrimary);
                }
                // Con progetto scelto (override o primario): solo i suoi .pubxml.
                // Fallback a tutti i profili della solution solo in auto-detect senza override
                // e solo se il primario non ha pubxml (scoperta iniziale).
                var hasProjectOverride = !string.IsNullOrWhiteSpace(publishProjectPathOverride);
                if (hasProjectOverride || fromPrimary.Count > 0)
                    info.PublishProfiles = fromPrimary;
                else
                    info.PublishProfiles = allProfiles;
                SelectActivePublishProfile(info, publishProfileNameOverride);
                // Non far cambiare progetto al profilo se l'utente ha già scelto il csproj.
                if (!hasProjectOverride)
                    ApplyActivePublishProfileSideEffects(info, anyClassic);
                else if (info.ActivePublishProfile != null
                    && !string.IsNullOrWhiteSpace(info.ActivePublishProfile.Configuration))
                    info.Configuration = info.ActivePublishProfile.Configuration;
            }
            ApplyPublishProjectFlags(info);
            return info;
        }

        /// <summary>
        /// Flag e target MSBuild dal csproj di pubblicazione attivo
        /// (progetto/profilo selezionati), non dalla sola presenza di un web in soluzione.
        /// </summary>
        private static void ApplyPublishProjectFlags(SolutionBuildInfo info)
        {
            if (info == null) return;
            info.IsWebApplication = false;
            info.IsSdkWeb = false;
            info.IsClassicWebApplication = false;
            info.IsSdkStyle = false;
            info.PublishMsBuildTarget = "Publish";
            var path = (info.PrimaryProjectPath ?? "").Trim();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return;
            var meta = ReadProjectMeta(path);
            info.IsSdkStyle = meta.IsSdk;
            info.IsSdkWeb = meta.IsSdkWeb;
            info.IsWebApplication = meta.IsWeb;
            // WPP / ASP.NET Framework: WebPublish. SDK Web (Core) e tutto il resto: Publish.
            info.IsClassicWebApplication = meta.IsWeb && !meta.IsSdk && !meta.IsSdkWeb;
            info.PublishMsBuildTarget = info.IsClassicWebApplication ? "WebPublish" : "Publish";
            var tfm = meta.Frameworks.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(tfm))
                info.TargetFramework = tfm;
        }

        private static void SelectActivePublishProfile(SolutionBuildInfo info, string publishProfileNameOverride)
        {
            if (info.PublishProfiles == null || info.PublishProfiles.Count == 0)
            {
                info.ActivePublishProfile = null;
                return;
            }
            info.ActivePublishProfile = SelectActiveProfile(info.PublishProfiles);
            if (string.IsNullOrWhiteSpace(publishProfileNameOverride)) return;
            var match = info.PublishProfiles.FirstOrDefault(p =>
                string.Equals(p.Name, publishProfileNameOverride.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match != null)
                info.ActivePublishProfile = match;
        }

        private static void ApplyActivePublishProfileSideEffects(SolutionBuildInfo info, bool anyClassic)
        {
            if (info.ActivePublishProfile == null) return;
            if (!string.IsNullOrWhiteSpace(info.ActivePublishProfile.Configuration))
                info.Configuration = info.ActivePublishProfile.Configuration;
            if (!string.IsNullOrWhiteSpace(info.ActivePublishProfile.ProjectPath)
                && File.Exists(info.ActivePublishProfile.ProjectPath))
            {
                info.PrimaryProjectPath = info.ActivePublishProfile.ProjectPath;
                var pubMeta = ReadProjectMeta(info.PrimaryProjectPath);
                var pubTfm = pubMeta.Frameworks.FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(pubTfm))
                    info.TargetFramework = pubTfm;
                if (!pubMeta.IsSdk)
                    info.Engine = BuildEngineKind.MsBuild;
                else if (!anyClassic)
                    info.Engine = BuildEngineKind.Dotnet;
            }
        }

        private static string ResolvePrimaryProject(List<string> projects, string detectedPrimary, string overridePath)
        {
            if (string.IsNullOrWhiteSpace(overridePath))
                return detectedPrimary;
            string fullOverride;
            try { fullOverride = Path.GetFullPath(overridePath.Trim()); }
            catch { return detectedPrimary; }
            if (!File.Exists(fullOverride))
                return detectedPrimary;
            // Preferisci il path già presente in solution (stesso file).
            if (projects != null)
            {
                foreach (var p in projects)
                {
                    if (!File.Exists(p)) continue;
                    try
                    {
                        if (string.Equals(Path.GetFullPath(p), fullOverride, StringComparison.OrdinalIgnoreCase))
                            return p;
                    }
                    catch { /* ignore */ }
                }
            }
            // Selezione manuale da Explorer: accetta il .csproj anche se non era in lista solution.
            return fullOverride;
        }

        private static PublishProfileInfo SelectActiveProfile(List<PublishProfileInfo> profiles)
        {
            if (profiles == null || profiles.Count == 0) return null;
            var folder = profiles.FirstOrDefault(p =>
                string.Equals(p.Name, "FolderProfile", StringComparison.OrdinalIgnoreCase)
                || string.Equals(p.WebPublishMethod, "FileSystem", StringComparison.OrdinalIgnoreCase));
            return folder ?? profiles[0];
        }

        /// <summary>Legge i .pubxml del progetto, sia C# (Properties) sia VB.NET (My Project).</summary>
        private static List<PublishProfileInfo> LoadPublishProfiles(string csprojPath)
        {
            var list = new List<PublishProfileInfo>();
            var projDir = Path.GetDirectoryName(csprojPath) ?? "";
            var dirs = new[]
            {
                Path.Combine(projDir, "Properties", "PublishProfiles"),
                Path.Combine(projDir, "My Project", "PublishProfiles"),
                Path.Combine(projDir, "PublishProfiles")
            };
            foreach (var dir in dirs)
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var file in Directory.GetFiles(dir, "*.pubxml").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                    list.Add(ReadPublishProfile(file, csprojPath));
            }
            return list;
        }

        /// <summary>Legge le impostazioni del profilo e usa i valori di ultimo utilizzo come ripiego.</summary>
        private static PublishProfileInfo ReadPublishProfile(string file, string csprojPath)
        {
            var info = new PublishProfileInfo
            {
                Name = Path.GetFileNameWithoutExtension(file),
                FilePath = file,
                ProjectPath = csprojPath
            };
            try
            {
                var doc = XDocument.Load(file);
                info.PublishUrl = ElementValue(doc, "PublishUrl");
                if (string.IsNullOrWhiteSpace(info.PublishUrl))
                    info.PublishUrl = ElementValue(doc, "PublishDir");
                info.WebPublishMethod = ElementValue(doc, "WebPublishMethod");
                if (string.IsNullOrWhiteSpace(info.WebPublishMethod))
                {
                    var protocol = ElementValue(doc, "PublishProtocol");
                    if (string.Equals(protocol, "FileSystem", StringComparison.OrdinalIgnoreCase))
                        info.WebPublishMethod = "FileSystem";
                }
                info.Configuration = ElementValue(doc, "Configuration");
                if (string.IsNullOrWhiteSpace(info.Configuration))
                    info.Configuration = ElementValue(doc, "LastUsedBuildConfiguration");
                info.Platform = ElementValue(doc, "Platform");
                if (string.IsNullOrWhiteSpace(info.Platform))
                    info.Platform = ElementValue(doc, "LastUsedPlatform");
                info.RuntimeIdentifier = ElementValue(doc, "RuntimeIdentifier");
            }
            catch { /* ignore */ }
            return info;
        }

        private static string ElementValue(XDocument doc, string localName)
        {
            var el = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == localName);
            return el == null ? "" : (el.Value ?? "").Trim();
        }

        private static int ScoreProject(ProjectMeta meta, string name, string solutionName, bool hasPubxml)
        {
            var score = 1;
            if (meta.IsWeb) score += 50;
            if (meta.IsWinExe) score += 25;
            if (meta.IsExe && !meta.IsWinExe) score += 15;
            if (meta.IsSdk && !meta.IsWeb) score += 10;
            if (hasPubxml) score += 20;
            if (!string.IsNullOrWhiteSpace(solutionName)
                && string.Equals(name, solutionName, StringComparison.OrdinalIgnoreCase))
                score += 40;
            if (name.IndexOf("test", StringComparison.OrdinalIgnoreCase) >= 0) score -= 40;
            if (name.IndexOf("library", StringComparison.OrdinalIgnoreCase) >= 0) score -= 5;
            if (!meta.IsPublishable) score -= 50;
            return score;
        }

        private static List<string> ListProjectPaths(string solutionPath, string solutionDir)
        {
            var ext = Path.GetExtension(solutionPath);
            if (string.Equals(ext, ".slnx", StringComparison.OrdinalIgnoreCase))
                return ListFromSlnx(solutionPath, solutionDir);
            return ListFromSln(solutionPath, solutionDir);
        }

        private static List<string> ListFromSln(string solutionPath, string solutionDir)
        {
            var text = File.ReadAllText(solutionPath);
            var list = new List<string>();
            foreach (Match m in SlnProjectRegex.Matches(text))
            {
                var rel = m.Groups[1].Value.Replace('/', Path.DirectorySeparatorChar);
                list.Add(Path.GetFullPath(Path.Combine(solutionDir, rel)));
            }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static List<string> ListFromSlnx(string solutionPath, string solutionDir)
        {
            var list = new List<string>();
            try
            {
                var doc = XDocument.Load(solutionPath);
                foreach (var el in doc.Descendants().Where(e => e.Name.LocalName == "Project"))
                {
                    var rel = (string)el.Attribute("Path");
                    if (string.IsNullOrWhiteSpace(rel)) continue;
                    if (!IsSupportedProjectFile(rel)) continue;
                    rel = rel.Replace('/', Path.DirectorySeparatorChar);
                    list.Add(Path.GetFullPath(Path.Combine(solutionDir, rel)));
                }
            }
            catch { /* ignore parse errors */ }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private sealed class ProjectMeta
        {
            public bool IsSdk { get; set; }
            public bool IsWeb { get; set; }
            public bool IsSdkWeb { get; set; }
            public bool IsWinExe { get; set; }
            public bool IsExe { get; set; }
            public bool IsPublishable { get; set; } = true;
            public List<string> Frameworks { get; set; } = new List<string>();
        }

        private static ProjectMeta ReadProjectMeta(string csprojPath)
        {
            var meta = new ProjectMeta();
            string raw;
            try { raw = File.ReadAllText(csprojPath); }
            catch { return meta; }

            if (Regex.IsMatch(raw, @"<Project\b[^>]*\bSdk\s*=", RegexOptions.IgnoreCase))
                meta.IsSdk = true;
            if (raw.IndexOf("Microsoft.NET.Sdk.Web", StringComparison.OrdinalIgnoreCase) >= 0
                || raw.IndexOf("Microsoft.NET.Sdk.BlazorWebAssembly", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                meta.IsWeb = true;
                meta.IsSdkWeb = true;
            }
            else if (raw.IndexOf("349c5851-65df-11da-9384-00065b846f21", StringComparison.OrdinalIgnoreCase) >= 0
                || raw.IndexOf("WebApplication.targets", StringComparison.OrdinalIgnoreCase) >= 0
                || raw.IndexOf("Microsoft.WebApplication.targets", StringComparison.OrdinalIgnoreCase) >= 0)
                meta.IsWeb = true;

            try
            {
                var doc = XDocument.Parse(raw);
                foreach (var el in doc.Descendants().Where(e => e.Name.LocalName == "TargetFramework" || e.Name.LocalName == "TargetFrameworks"))
                {
                    var val = (el.Value ?? "").Trim();
                    if (string.IsNullOrWhiteSpace(val)) continue;
                    foreach (var part in val.Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        var tfm = part.Trim();
                        if (tfm.Length > 0 && !meta.Frameworks.Contains(tfm, StringComparer.OrdinalIgnoreCase))
                            meta.Frameworks.Add(tfm);
                    }
                }
                foreach (var el in doc.Descendants().Where(e => e.Name.LocalName == "TargetFrameworkVersion"))
                {
                    var mapped = MapFrameworkVersion(el.Value);
                    if (!string.IsNullOrWhiteSpace(mapped) && !meta.Frameworks.Contains(mapped, StringComparer.OrdinalIgnoreCase))
                        meta.Frameworks.Add(mapped);
                }
                var outputType = ElementValue(doc, "OutputType");
                if (string.Equals(outputType, "WinExe", StringComparison.OrdinalIgnoreCase))
                {
                    meta.IsWinExe = true;
                    meta.IsExe = true;
                }
                else if (string.Equals(outputType, "Exe", StringComparison.OrdinalIgnoreCase))
                    meta.IsExe = true;
                var publishable = ElementValue(doc, "IsPublishable");
                if (string.Equals(publishable, "false", StringComparison.OrdinalIgnoreCase))
                    meta.IsPublishable = false;
            }
            catch { /* malformed xml */ }

            return meta;
        }

        public static string MapFrameworkVersion(string version)
        {
            if (string.IsNullOrWhiteSpace(version)) return "";
            var v = version.Trim();
            if (v.StartsWith("v", StringComparison.OrdinalIgnoreCase))
                v = v.Substring(1);
            var compact = v.Replace(".", "");
            if (compact.Length == 0) return "";
            return "net" + compact;
        }
    }
}
