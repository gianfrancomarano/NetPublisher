using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using NetPublisher.Models;
using NetPublisher.UI;

namespace NetPublisher.Services
{
    /// <summary>
    /// Pubblica su GitHub la cartella Pubblicato (già generata da Visual Studio):
    /// creazione GitHub Release (tag) + upload dei file non compressi come asset.
    /// La compressione la offre GitHub (Source code zip/tar sulla Release).
    /// Usa il PAT della connessione Git selezionata nel profilo.
    /// </summary>
    public sealed class GitHubReleaseService
    {
        private static readonly HttpClient Http = new HttpClient
        {
            Timeout = TimeSpan.FromMinutes(30)
        };

        private sealed class GitHubRelease
        {
            [JsonPropertyName("id")]
            public long Id { get; set; }
            [JsonPropertyName("html_url")]
            public string HtmlUrl { get; set; }
            [JsonPropertyName("upload_url")]
            public string UploadUrl { get; set; }
        }

        private sealed class GitHubReleaseDto
        {
            [JsonPropertyName("id")]
            public long Id { get; set; }
            [JsonPropertyName("tag_name")]
            public string TagName { get; set; }
            [JsonPropertyName("name")]
            public string Name { get; set; }
            [JsonPropertyName("html_url")]
            public string HtmlUrl { get; set; }
            [JsonPropertyName("published_at")]
            public DateTimeOffset? PublishedAt { get; set; }
            [JsonPropertyName("created_at")]
            public DateTimeOffset? CreatedAt { get; set; }
            [JsonPropertyName("draft")]
            public bool Draft { get; set; }
            [JsonPropertyName("prerelease")]
            public bool Prerelease { get; set; }
            [JsonPropertyName("assets")]
            public List<GitHubAssetDto> Assets { get; set; }
        }

        private sealed class GitHubAssetDto
        {
            [JsonPropertyName("size")]
            public long Size { get; set; }
        }

        public async Task<IList<GitHubReleaseInfo>> ListReleasesAsync(SolutionProfile profile, CancellationToken ct)
        {
            string owner, repo, token;
            ResolveRepoAuth(profile, out owner, out repo, out token);
            var list = new List<GitHubReleaseInfo>();
            var page = 1;
            while (page <= 20)
            {
                var url = "https://api.github.com/repos/" + owner + "/" + repo
                    + "/releases?per_page=100&page=" + page;
                using (var req = NewGitHubRequest(HttpMethod.Get, url, token))
                using (var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false))
                {
                    var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                        throw new InvalidOperationException(
                            "GitHub elenco release fallito (" + (int)resp.StatusCode + "): " + Truncate(text));
                    var pageItems = JsonSerializer.Deserialize<List<GitHubReleaseDto>>(text)
                        ?? new List<GitHubReleaseDto>();
                    foreach (var dto in pageItems)
                    {
                        if (dto == null || dto.Id <= 0) continue;
                        var assets = dto.Assets ?? new List<GitHubAssetDto>();
                        list.Add(new GitHubReleaseInfo
                        {
                            Id = dto.Id,
                            TagName = dto.TagName ?? "",
                            Name = dto.Name ?? "",
                            HtmlUrl = dto.HtmlUrl ?? "",
                            PublishedAt = dto.PublishedAt,
                            CreatedAt = dto.CreatedAt,
                            Draft = dto.Draft,
                            Prerelease = dto.Prerelease,
                            AssetCount = assets.Count,
                            AssetBytes = assets.Sum(a => a != null ? a.Size : 0)
                        });
                    }
                    if (pageItems.Count < 100) break;
                }
                page++;
            }
            return list;
        }

        public async Task DeleteReleaseAsync(
            SolutionProfile profile,
            long releaseId,
            string tagName,
            Action<string> log,
            CancellationToken ct)
        {
            if (releaseId <= 0) throw new InvalidOperationException("Id release GitHub non valido.");
            string owner, repo, token;
            ResolveRepoAuth(profile, out owner, out repo, out token);
            var url = "https://api.github.com/repos/" + owner + "/" + repo + "/releases/" + releaseId;
            using (var req = NewGitHubRequest(HttpMethod.Delete, url, token))
            using (var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false))
            {
                var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                    throw new InvalidOperationException(
                        "GitHub eliminazione release fallita (" + (int)resp.StatusCode + "): " + Truncate(text));
            }
            log?.Invoke("Git: eliminata release " + (string.IsNullOrWhiteSpace(tagName) ? releaseId.ToString() : tagName));
            var tag = (tagName ?? "").Trim();
            if (tag.StartsWith("refs/tags/", StringComparison.OrdinalIgnoreCase))
                tag = tag.Substring("refs/tags/".Length);
            if (string.IsNullOrWhiteSpace(tag)) return;
            var tagUrl = "https://api.github.com/repos/" + owner + "/" + repo
                + "/git/refs/tags/" + Uri.EscapeDataString(tag);
            try
            {
                using (var req = NewGitHubRequest(HttpMethod.Delete, tagUrl, token))
                using (var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false))
                {
                    if (resp.IsSuccessStatusCode)
                        log?.Invoke("Git: eliminato tag " + tag);
                }
            }
            catch (Exception ex)
            {
                log?.Invoke("Git: tag " + tag + " non eliminato: " + ex.Message);
            }
        }

        private static void ResolveRepoAuth(SolutionProfile profile, out string owner, out string repo, out string token)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            var git = profile.Git ?? throw new InvalidOperationException("Configurazione Git assente nel profilo.");
            var remoteUrl = (git.RemoteUrl ?? "").Trim();
            if (string.IsNullOrWhiteSpace(remoteUrl))
                throw new InvalidOperationException("Imposta l'URL remoto GitHub (scheda Git).");
            token = ResolveToken(git);
            if (string.IsNullOrWhiteSpace(token))
                throw new InvalidOperationException(
                    "Nessun Personal Access Token GitHub per la connessione Git selezionata (Connessioni → Git).");
            ParseOwnerRepo(remoteUrl, out owner, out repo);
        }

        /// <summary>
        /// Controlla URL/PAT e se il repo remoto ha almeno un commit (Release non funziona su repo vuoto).
        /// </summary>
        public async Task<GitHubRepoProbeResult> ProbeRepositoryAsync(SolutionProfile profile, CancellationToken ct)
        {
            var result = new GitHubRepoProbeResult();
            try
            {
                string owner, repo, token;
                ResolveRepoAuth(profile, out owner, out repo, out token);
                result.OwnerRepo = owner + "/" + repo;
                var url = "https://api.github.com/repos/" + owner + "/" + repo;
                using (var req = NewGitHubRequest(HttpMethod.Get, url, token))
                using (var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false))
                {
                    var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if ((int)resp.StatusCode == 404)
                    {
                        result.ConfigError = "Repository GitHub non trovato: «" + result.OwnerRepo
                            + "». Verifica URL remoto e permessi del PAT.";
                        return result;
                    }
                    if (!resp.IsSuccessStatusCode)
                    {
                        result.ConfigError = "GitHub non raggiungibile (" + (int)resp.StatusCode + "): " + Truncate(text);
                        return result;
                    }
                    using (var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text))
                    {
                        var root = doc.RootElement;
                        if (root.TryGetProperty("default_branch", out var branchEl))
                            result.DefaultBranch = branchEl.GetString() ?? "";
                        var size = 0;
                        if (root.TryGetProperty("size", out var sizeEl) && sizeEl.ValueKind == JsonValueKind.Number)
                            size = sizeEl.GetInt32();
                        var pushedAt = root.TryGetProperty("pushed_at", out var pushedEl)
                            && pushedEl.ValueKind == JsonValueKind.String
                                ? pushedEl.GetString()
                                : null;
                        result.IsEmpty = size <= 0 || string.IsNullOrWhiteSpace(pushedAt);
                    }
                    result.ConfigOk = true;
                    return result;
                }
            }
            catch (InvalidOperationException ex)
            {
                result.ConfigError = ex.Message;
                return result;
            }
            catch (Exception ex)
            {
                result.ConfigError = "Verifica GitHub non riuscita: " + ex.Message;
                return result;
            }
        }

        /// <summary>
        /// Blocca Release se config incompleta o repo vuoto senza Sorgenti nello stesso passaggio.
        /// </summary>
        public async Task EnsureReadyForReleaseAsync(
            SolutionProfile profile,
            bool sourcesInSameRun,
            Action<string> log,
            CancellationToken ct)
        {
            var probe = await ProbeRepositoryAsync(profile, ct).ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(probe.ConfigError))
                throw new InvalidOperationException(probe.ConfigError);
            if (!probe.IsEmpty)
                return;
            if (sourcesInSameRun)
            {
                log?.Invoke("Release: repository «" + probe.OwnerRepo
                    + "» ancora vuoto — Sorgenti nello stesso Distribuisci lo popolerà prima della Release.");
                return;
            }
            throw new InvalidOperationException(
                "Il repository GitHub «" + probe.OwnerRepo + "» è vuoto: non si può creare una Release. "
                + "Spunta anche «Sorgenti» (push iniziale) oppure esegui prima Distribuisci Sorgenti.");
        }

        private static HttpRequestMessage NewGitHubRequest(HttpMethod method, string url, string token)
        {
            var req = new HttpRequestMessage(method, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("token", token);
            req.Headers.UserAgent.Add(new ProductInfoHeaderValue("NetPublisher", "1.0"));
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            return req;
        }

        public async Task PublishAsync(
            SolutionProfile profile,
            ProcessProgress progress,
            Action<string> log,
            CancellationToken ct,
            int rangeStart = 0,
            int rangeEnd = 100)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            var git = profile.Git ?? throw new InvalidOperationException("Configurazione Git assente nel profilo.");
            var remoteUrl = (git.RemoteUrl ?? "").Trim();
            if (string.IsNullOrWhiteSpace(remoteUrl))
                throw new InvalidOperationException("Imposta l'URL remoto GitHub (scheda Git).");
            var token = ResolveToken(git);
            if (string.IsNullOrWhiteSpace(token))
                throw new InvalidOperationException(
                    "Nessun Personal Access Token GitHub per la connessione Git selezionata (Connessioni → Git).");
            string owner, repo;
            ParseOwnerRepo(remoteUrl, out owner, out repo);

            var span = Math.Max(1, rangeEnd - rangeStart);
            Func<int, int> map = local => rangeStart + local * span / 100;

            // 1) cartella publish (riempita da Visual Studio)
            progress?.ReportGlobal(map(8), "Release: lettura cartella publish…");
            var publishDir = LocalPublishService.GetPublishDirectory(profile);
            if (!Directory.Exists(publishDir)
                || Directory.GetFiles(publishDir, "*", SearchOption.AllDirectories).Length == 0)
                throw new InvalidOperationException(
                    "Nessun file nella cartella Pubblicato («" + publishDir + "»). Usa Pubblica.");
            log?.Invoke("Release: cartella publish in " + publishDir);

            var version = ResolveVersion(profile, publishDir, log);
            var tag = BuildTagName(git, version);
            log?.Invoke("Release: versione progetto " + version + " → tag " + tag);

            var excludes = profile.Ftp != null ? profile.Ftp.ExcludePatterns : null;
            var allFiles = PublishFilterService.ListPublishFiles(publishDir, excludes);
            if (allFiles == null || allFiles.Length == 0)
                throw new InvalidOperationException(
                    "Nessun file nella cartella Pubblicato («" + publishDir + "»). Usa Pubblica.");
            var files = FilterNonEmptyFiles(allFiles, publishDir, log);
            if (files.Length == 0)
                throw new InvalidOperationException(
                    "Nessun file con contenuto nella cartella Pubblicato («" + publishDir + "»). GitHub rifiuta asset vuoti.");
            log?.Invoke("Release: " + files.Length + " file da caricare (non compressi; GitHub offre zip/tar del codice sulla Release).");

            // 2) sempre: svuota tutte le Release (+ tag), poi ripubblica da zero
            progress?.ReportGlobal(map(15), "Release: svuota precedenti…");
            log?.Invoke("Release: svuota e ripubblica — eliminazione di eventuali Release/tag precedenti…");
            await DeleteAllExistingReleasesAsync(profile, log, ct).ConfigureAwait(false);

            progress?.ReportGlobal(map(25), "Release: ripubblica…");
            var release = await CreateReleaseAsync(
                owner, repo, token, git, tag, profile.SolutionName, log, ct).ConfigureAwait(false);
            log?.Invoke("Release ripubblicata: " + release.HtmlUrl);

            // 3) upload file-per-file (asset non compressi)
            progress?.ReportGlobal(map(30), "Release: upload file…");
            progress?.BeginTransfer("Release assets", files.Length, map(30), map(99));
            for (var i = 0; i < files.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var file = files[i];
                var relative = PublishFilterService.GetRelativePath(publishDir, file);
                var assetName = ToAssetName(relative);
                var pct = map(30) + ((i + 1) * (map(99) - map(30)) / Math.Max(1, files.Length));
                progress?.ReportPhase(pct, "Release" + Environment.NewLine + relative);
                progress?.ReportFile(relative);
                await UploadAssetAsync(owner, repo, token, release.Id, file, assetName, log, ct)
                    .ConfigureAwait(false);
            }
            progress?.EndTransfer("Release: " + files.Length + " file caricati");
            progress?.ReportGlobal(map(100), "Release: pubblicata ✓");
        }

        private static string BuildTagName(GitConfig git, string version)
        {
            var prefix = git != null && !string.IsNullOrWhiteSpace(git.TagPrefix)
                ? git.TagPrefix.Trim()
                : "v";
            return prefix + (version ?? "").Trim();
        }

        /// <summary>
        /// Svuota il canale Release: elimina tutte le GitHub Release (+ tag) del repo.
        /// Ogni Distribuisci Release riparte da zero (una sola pubblicazione attiva).
        /// </summary>
        private async Task DeleteAllExistingReleasesAsync(
            SolutionProfile profile,
            Action<string> log,
            CancellationToken ct)
        {
            IList<GitHubReleaseInfo> releases;
            try
            {
                releases = await ListReleasesAsync(profile, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "Impossibile elencare le release esistenti prima della ripubblicazione: " + ex.Message, ex);
            }
            if (releases == null || releases.Count == 0)
            {
                log?.Invoke("Release: canale già vuoto.");
                return;
            }

            log?.Invoke("Release: svuoto " + releases.Count + " release…");
            foreach (var rel in releases
                .OrderBy(r => r.PublishedAt ?? r.CreatedAt ?? DateTimeOffset.MinValue)
                .ThenBy(r => r.Id))
            {
                ct.ThrowIfCancellationRequested();
                if (rel == null || rel.Id <= 0) continue;
                var label = string.IsNullOrWhiteSpace(rel.TagName) ? rel.Name : rel.TagName;
                log?.Invoke("Release: elimino «" + label + "»…");
                await DeleteReleaseAsync(profile, rel.Id, rel.TagName, log, ct).ConfigureAwait(false);
            }
            log?.Invoke("Release: canale svuotato.");
        }

        private static string ResolveVersion(SolutionProfile profile, string publishDir, Action<string> log)
        {
            string primaryPath = null;
            string assemblyName = null;
            try
            {
                var info = SolutionBuildDetector.Detect(
                    profile.SolutionPath,
                    profile.PublishProjectPath,
                    profile.PublishProfileName);
                primaryPath = info != null ? info.PrimaryProjectPath : null;
            }
            catch (Exception ex)
            {
                log?.Invoke("Release: rilevamento progetto primario non riuscito: " + ex.Message);
            }
            if (!string.IsNullOrWhiteSpace(primaryPath) && File.Exists(primaryPath))
            {
                assemblyName = ReadMsBuildElement(primaryPath, "AssemblyName");
                var fromProj = ReadVersionFromProjectTree(primaryPath);
                if (!string.IsNullOrWhiteSpace(fromProj))
                {
                    log?.Invoke("Release: versione da progetto → " + fromProj);
                    return fromProj;
                }
            }
            var fromExe = ReadVersionFromPublishExe(publishDir, assemblyName, profile.SolutionName);
            if (!string.IsNullOrWhiteSpace(fromExe))
            {
                log?.Invoke("Release: versione da exe Publish → " + fromExe);
                return fromExe;
            }
            log?.Invoke("Release: versione progetto non trovata — uso fallback 1.0.0");
            return "1.0.0";
        }

        private static string ReadVersionFromProjectTree(string csprojPath)
        {
            var fromCsproj = ReadVersionElements(csprojPath);
            if (!string.IsNullOrWhiteSpace(fromCsproj)) return fromCsproj;
            var dir = Path.GetDirectoryName(csprojPath);
            while (!string.IsNullOrWhiteSpace(dir))
            {
                var props = Path.Combine(dir, "Directory.Build.props");
                if (File.Exists(props))
                {
                    var fromProps = ReadVersionElements(props);
                    if (!string.IsNullOrWhiteSpace(fromProps)) return fromProps;
                }
                var parent = Path.GetDirectoryName(dir);
                if (string.Equals(parent, dir, StringComparison.OrdinalIgnoreCase)) break;
                dir = parent;
            }
            return "";
        }

        private static string ReadVersionElements(string xmlPath)
        {
            var version = NormalizeVersion(ReadMsBuildElement(xmlPath, "Version"));
            if (!string.IsNullOrWhiteSpace(version)) return version;
            return NormalizeVersion(ReadMsBuildElement(xmlPath, "VersionPrefix"));
        }

        private static bool IsConcreteVersionToken(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return false;
            return raw.IndexOf('$') < 0;
        }

        private static string ReadMsBuildElement(string xmlPath, string localName)
        {
            if (string.IsNullOrWhiteSpace(xmlPath) || !File.Exists(xmlPath)) return "";
            try
            {
                var doc = XDocument.Load(xmlPath);
                var el = doc.Descendants().FirstOrDefault(e =>
                    string.Equals(e.Name.LocalName, localName, StringComparison.OrdinalIgnoreCase));
                return el == null ? "" : (el.Value ?? "").Trim();
            }
            catch
            {
                return "";
            }
        }

        private static string ReadVersionFromPublishExe(string publishDir, string assemblyName, string solutionName)
        {
            if (string.IsNullOrWhiteSpace(publishDir) || !Directory.Exists(publishDir)) return "";
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(assemblyName))
                candidates.Add(Path.Combine(publishDir, assemblyName.Trim() + ".exe"));
            if (!string.IsNullOrWhiteSpace(solutionName))
                candidates.Add(Path.Combine(publishDir, solutionName.Trim() + ".exe"));
            foreach (var path in candidates)
            {
                if (File.Exists(path))
                {
                    var v = ReadExeVersion(path);
                    if (!string.IsNullOrWhiteSpace(v)) return v;
                }
            }
            try
            {
                foreach (var exe in Directory.GetFiles(publishDir, "*.exe", SearchOption.TopDirectoryOnly)
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    var name = Path.GetFileName(exe) ?? "";
                    if (name.IndexOf("vshost", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    var v = ReadExeVersion(exe);
                    if (!string.IsNullOrWhiteSpace(v)) return v;
                }
            }
            catch { /* ignore */ }
            return "";
        }

        private static string ReadExeVersion(string exePath)
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(exePath);
                var raw = info.ProductVersion;
                if (string.IsNullOrWhiteSpace(raw)) raw = info.FileVersion;
                return NormalizeVersion(raw);
            }
            catch
            {
                return "";
            }
        }

        private static string NormalizeVersion(string raw)
        {
            if (!IsConcreteVersionToken(raw)) return "";
            var text = raw.Trim();
            var plus = text.IndexOf('+');
            if (plus >= 0) text = text.Substring(0, plus);
            text = text.Trim();
            if (text.Length == 0) return "";
            Version v;
            if (Version.TryParse(text, out v))
            {
                if (v.Revision > 0)
                    return v.Major + "." + v.Minor + "." + Math.Max(0, v.Build) + "." + v.Revision;
                return v.Major + "." + v.Minor + "." + Math.Max(0, v.Build);
            }
            return text;
        }

        private static string ResolveToken(GitConfig git)
        {
            var store = GitConnectionStore.Instance;
            if (store != null && git != null && !string.IsNullOrWhiteSpace(git.ConnectionId))
            {
                var t = store.ResolvePersonalAccessToken(git.ConnectionId);
                if (!string.IsNullOrWhiteSpace(t)) return t.Trim();
            }
            var prefs = PreferencesStore.Instance;
            if (prefs != null && prefs.Current != null && !string.IsNullOrWhiteSpace(prefs.Current.GitPersonalAccessToken))
                return prefs.Current.GitPersonalAccessToken.Trim();
            return "";
        }

        private static void ParseOwnerRepo(string remoteUrl, out string owner, out string repo)
        {
            owner = "";
            repo = "";
            var url = (remoteUrl ?? "").Trim();
            if (url.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                url = url.Substring(0, url.Length - 4);
            var idx = url.IndexOf("github.com", StringComparison.OrdinalIgnoreCase);
            if (idx < 0)
                throw new InvalidOperationException("URL remoto non GitHub: " + remoteUrl);
            var rest = url.Substring(idx + "github.com".Length).TrimStart(':', '/');
            var parts = rest.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
                throw new InvalidOperationException("URL remoto GitHub non valido: " + remoteUrl);
            owner = parts[0].Trim();
            repo = parts[1].Trim().TrimEnd('/');
            if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(repo))
                throw new InvalidOperationException("URL remoto GitHub non valido: " + remoteUrl);
        }

        /// <summary>Nome asset GitHub: percorso relativo con / sostituiti (niente path separator nell'API).</summary>
        private static string ToAssetName(string relativePath)
        {
            var rel = (relativePath ?? "").Trim().Replace('\\', '/');
            while (rel.StartsWith("./", StringComparison.Ordinal))
                rel = rel.Substring(2);
            if (string.IsNullOrWhiteSpace(rel))
                return "file.bin";
            var name = rel.Replace('/', '_');
            return Sanitize(name);
        }

        private static async Task<GitHubRelease> CreateReleaseAsync(
            string owner, string repo, string token, GitConfig git, string tag,
            string solutionName, Action<string> log, CancellationToken ct)
        {
            var branch = string.IsNullOrWhiteSpace(git.Branch) ? "main" : git.Branch.Trim();
            var payload = new
            {
                tag_name = tag,
                target_commitish = branch,
                name = (string.IsNullOrWhiteSpace(solutionName) ? "Release" : solutionName) + " " + tag,
                body = "Release generata da NetPublisher.\n\n"
                    + "Asset: file della cartella Pubblicato (non compressi).\n"
                    + "Per uno scarico compresso del codice al tag usa «Source code (zip)» / «Source code (tar.gz)» offerti da GitHub.",
                draft = false,
                prerelease = false
            };
            var json = JsonSerializer.Serialize(payload);
            using (var req = new HttpRequestMessage(HttpMethod.Post, "https://api.github.com/repos/" + owner + "/" + repo + "/releases"))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("token", token);
                req.Headers.UserAgent.Add(new ProductInfoHeaderValue("NetPublisher", "1.0"));
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
                req.Content = new StringContent(json, Encoding.UTF8, "application/json");
                using (var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false))
                {
                    var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                        throw new InvalidOperationException(DescribeCreateReleaseFailure((int)resp.StatusCode, text, branch));
                    var rel = JsonSerializer.Deserialize<GitHubRelease>(text);
                    if (rel == null || rel.Id == 0)
                        throw new InvalidOperationException("Risposta GitHub inattesa: " + Truncate(text));
                    return rel;
                }
            }
        }

        /// <summary>Messaggio chiaro per repo vuoto / branch assente (422 target_commitish).</summary>
        private static string DescribeCreateReleaseFailure(int statusCode, string body, string branch)
        {
            var text = body ?? "";
            if (text.IndexOf("Repository is empty", StringComparison.OrdinalIgnoreCase) >= 0
                || (text.IndexOf("target_commitish", StringComparison.OrdinalIgnoreCase) >= 0
                    && text.IndexOf("\"invalid\"", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                return "GitHub: il repository è vuoto (nessun commit). "
                    + "Una Release richiede almeno un commit sul branch «" + branch + "». "
                    + "In Distribuisci spunta anche «Sorgenti» (oppure fai un push iniziale), poi ripeti Release.";
            }
            return "GitHub creazione release fallita (" + statusCode + "): " + Truncate(text);
        }

        /// <summary>GitHub richiede size ≥ 1: esclude file vuoti e li segnala nel log.</summary>
        private static string[] FilterNonEmptyFiles(string[] allFiles, string publishDir, Action<string> log)
        {
            var kept = new List<string>(allFiles.Length);
            var skipped = 0;
            foreach (var file in allFiles)
            {
                long length;
                try { length = new FileInfo(file).Length; }
                catch (IOException) { length = 0; }
                catch (UnauthorizedAccessException) { length = 0; }
                if (length < 1)
                {
                    skipped++;
                    var relative = PublishFilterService.GetRelativePath(publishDir, file);
                    log?.Invoke("Release: saltato file vuoto (GitHub non accetta size 0) → " + relative);
                    continue;
                }
                kept.Add(file);
            }
            if (skipped > 0)
                log?.Invoke("Release: esclusi " + skipped + " file vuoti.");
            return kept.ToArray();
        }

        private static async Task UploadAssetAsync(
            string owner, string repo, string token, long releaseId,
            string filePath, string assetName, Action<string> log, CancellationToken ct)
        {
            var length = new FileInfo(filePath).Length;
            if (length < 1)
            {
                log?.Invoke("Release: saltato file vuoto → " + assetName);
                return;
            }

            var url = "https://uploads.github.com/repos/" + owner + "/" + repo
                + "/releases/" + releaseId + "/assets?name=" + Uri.EscapeDataString(assetName);
            using (var req = new HttpRequestMessage(HttpMethod.Post, url))
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("token", token);
                req.Headers.UserAgent.Add(new ProductInfoHeaderValue("NetPublisher", "1.0"));
                req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
                var bytes = File.ReadAllBytes(filePath);
                req.Content = new ByteArrayContent(bytes);
                req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                using (var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false))
                {
                    var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                        throw new InvalidOperationException(
                            "GitHub upload asset fallito per «" + assetName + "» ("
                            + (int)resp.StatusCode + "): " + Truncate(text));
                    log?.Invoke("Release: asset caricato → " + assetName);
                }
            }
        }

        private static string Sanitize(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "App";
            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(value.Length);
            foreach (var ch in value)
                sb.Append(Array.IndexOf(invalid, ch) >= 0 ? '_' : ch);
            var result = sb.ToString().Trim();
            return string.IsNullOrWhiteSpace(result) ? "App" : result;
        }

        private static string Truncate(string text, int max = 500)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Length <= max ? text : text.Substring(0, max);
        }

    }

    /// <summary>Esito verifica repo prima di Release / Distribuisci GitHub.</summary>
    public sealed class GitHubRepoProbeResult
    {
        public bool ConfigOk { get; set; }
        public bool IsEmpty { get; set; }
        public string ConfigError { get; set; }
        public string OwnerRepo { get; set; }
        public string DefaultBranch { get; set; }
    }

    public sealed class GitHubReleaseInfo
    {
        public long Id { get; set; }
        public string TagName { get; set; } = "";
        public string Name { get; set; } = "";
        public string HtmlUrl { get; set; } = "";
        public DateTimeOffset? PublishedAt { get; set; }
        public DateTimeOffset? CreatedAt { get; set; }
        public bool Draft { get; set; }
        public bool Prerelease { get; set; }
        public int AssetCount { get; set; }
        public long AssetBytes { get; set; }
    }
}


