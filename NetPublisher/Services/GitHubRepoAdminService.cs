using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using NetPublisher.Models;

namespace NetPublisher.Services
{
    /// <summary>
    /// Amministrazione repository GitHub via API (elenco / crea / rinomina / elimina).
    /// Usa il PAT della connessione Git (Connessioni → Git).
    /// </summary>
    public sealed class GitHubRepoAdminService
    {
        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            var c = new HttpClient();
            c.Timeout = TimeSpan.FromMinutes(2);
            return c;
        }

        public sealed class RepoInfo
        {
            public string Name { get; set; } = "";
            public string FullName { get; set; } = "";
            public string HtmlUrl { get; set; } = "";
            public string CloneUrl { get; set; } = "";
            public string SshUrl { get; set; } = "";
            public bool Private { get; set; }
            public string DefaultBranch { get; set; } = "main";
            public string Description { get; set; } = "";
        }

        private sealed class RepoDto
        {
            [JsonPropertyName("name")]
            public string Name { get; set; }
            [JsonPropertyName("full_name")]
            public string FullName { get; set; }
            [JsonPropertyName("html_url")]
            public string HtmlUrl { get; set; }
            [JsonPropertyName("clone_url")]
            public string CloneUrl { get; set; }
            [JsonPropertyName("ssh_url")]
            public string SshUrl { get; set; }
            [JsonPropertyName("private")]
            public bool Private { get; set; }
            [JsonPropertyName("default_branch")]
            public string DefaultBranch { get; set; }
            [JsonPropertyName("description")]
            public string Description { get; set; }
            [JsonPropertyName("owner")]
            public OwnerDto Owner { get; set; }
        }

        private sealed class OwnerDto
        {
            [JsonPropertyName("login")]
            public string Login { get; set; }
        }

        private sealed class UserDto
        {
            [JsonPropertyName("login")]
            public string Login { get; set; }
        }

        public async Task<string> ResolveAuthenticatedLoginAsync(string token, CancellationToken ct)
        {
            token = (token ?? "").Trim();
            if (string.IsNullOrWhiteSpace(token))
                throw new InvalidOperationException("Personal Access Token assente.");
            using (var req = NewRequest(HttpMethod.Get, "https://api.github.com/user", token))
            using (var resp = await Http.SendAsync(req, ct).ConfigureAwait(false))
            {
                var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                    throw new InvalidOperationException(
                        "GitHub /user fallito (" + (int)resp.StatusCode + "): " + Truncate(text));
                var user = JsonSerializer.Deserialize<UserDto>(text);
                var login = user != null ? (user.Login ?? "").Trim() : "";
                if (string.IsNullOrWhiteSpace(login))
                    throw new InvalidOperationException("Risposta GitHub /user senza login.");
                return login;
            }
        }

        public async Task<IList<RepoInfo>> ListReposAsync(string token, CancellationToken ct)
        {
            token = (token ?? "").Trim();
            if (string.IsNullOrWhiteSpace(token))
                throw new InvalidOperationException("Personal Access Token assente.");

            var list = new List<RepoInfo>();
            var page = 1;
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var url = "https://api.github.com/user/repos?per_page=100&page=" + page
                          + "&affiliation=owner&sort=updated";
                using (var req = NewRequest(HttpMethod.Get, url, token))
                using (var resp = await Http.SendAsync(req, ct).ConfigureAwait(false))
                {
                    var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                        throw new InvalidOperationException(
                            "GitHub elenco repo fallito (" + (int)resp.StatusCode + "): " + Truncate(text));
                    var pageItems = JsonSerializer.Deserialize<List<RepoDto>>(text) ?? new List<RepoDto>();
                    if (pageItems.Count == 0)
                        break;
                    foreach (var dto in pageItems)
                    {
                        if (dto == null || string.IsNullOrWhiteSpace(dto.Name))
                            continue;
                        list.Add(ToInfo(dto));
                    }
                    if (pageItems.Count < 100)
                        break;
                    page++;
                    if (page > 50)
                        break;
                }
            }
            return list;
        }

        public async Task<RepoInfo> CreateRepoAsync(
            string token,
            string name,
            string description,
            bool isPrivate,
            CancellationToken ct)
        {
            token = (token ?? "").Trim();
            name = (name ?? "").Trim();
            if (string.IsNullOrWhiteSpace(token))
                throw new InvalidOperationException("Personal Access Token assente.");
            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidOperationException("Nome repository obbligatorio.");
            if (string.IsNullOrWhiteSpace(description))
                throw new InvalidOperationException("Descrizione repository obbligatoria.");

            var payload = new
            {
                name = name,
                description = description.Trim(),
                @private = isPrivate,
                auto_init = false
            };
            var json = JsonSerializer.Serialize(payload);
            using (var req = NewRequest(HttpMethod.Post, "https://api.github.com/user/repos", token))
            {
                req.Content = new StringContent(json, Encoding.UTF8, "application/json");
                using (var resp = await Http.SendAsync(req, ct).ConfigureAwait(false))
                {
                    var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                        throw new InvalidOperationException(
                            "GitHub creazione repo fallita (" + (int)resp.StatusCode + "): " + Truncate(text));
                    var dto = JsonSerializer.Deserialize<RepoDto>(text);
                    if (dto == null || string.IsNullOrWhiteSpace(dto.CloneUrl))
                        throw new InvalidOperationException("Risposta GitHub creazione repo inattesa.");
                    return ToInfo(dto);
                }
            }
        }

        public async Task<RepoInfo> RenameRepoAsync(
            string token,
            string owner,
            string currentName,
            string newName,
            CancellationToken ct)
        {
            token = (token ?? "").Trim();
            owner = (owner ?? "").Trim();
            currentName = (currentName ?? "").Trim();
            newName = (newName ?? "").Trim();
            if (string.IsNullOrWhiteSpace(token))
                throw new InvalidOperationException("Personal Access Token assente.");
            if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(currentName))
                throw new InvalidOperationException("Owner/nome repository mancanti.");
            if (string.IsNullOrWhiteSpace(newName))
                throw new InvalidOperationException("Nuovo nome obbligatorio.");

            var url = "https://api.github.com/repos/" + Uri.EscapeDataString(owner)
                      + "/" + Uri.EscapeDataString(currentName);
            var payload = new { name = newName };
            var json = JsonSerializer.Serialize(payload);
            using (var req = NewRequest(new HttpMethod("PATCH"), url, token))
            {
                req.Content = new StringContent(json, Encoding.UTF8, "application/json");
                using (var resp = await Http.SendAsync(req, ct).ConfigureAwait(false))
                {
                    var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                        throw new InvalidOperationException(
                            "GitHub rinomina repo fallita (" + (int)resp.StatusCode + "): " + Truncate(text));
                    var dto = JsonSerializer.Deserialize<RepoDto>(text);
                    if (dto == null || string.IsNullOrWhiteSpace(dto.CloneUrl))
                        throw new InvalidOperationException("Risposta GitHub rinomina inattesa.");
                    return ToInfo(dto);
                }
            }
        }

        /// <summary>Aggiorna la descrizione (About) del repository su GitHub.</summary>
        public async Task<RepoInfo> UpdateDescriptionAsync(
            string token,
            string owner,
            string name,
            string description,
            CancellationToken ct)
        {
            token = (token ?? "").Trim();
            owner = (owner ?? "").Trim();
            name = (name ?? "").Trim();
            if (string.IsNullOrWhiteSpace(token))
                throw new InvalidOperationException("Personal Access Token assente.");
            if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(name))
                throw new InvalidOperationException("Owner/nome repository mancanti.");
            if (string.IsNullOrWhiteSpace(description))
                throw new InvalidOperationException("Descrizione repository obbligatoria.");

            var url = "https://api.github.com/repos/" + Uri.EscapeDataString(owner)
                      + "/" + Uri.EscapeDataString(name);
            var payload = new { description = description.Trim() };
            var json = JsonSerializer.Serialize(payload);
            using (var req = NewRequest(new HttpMethod("PATCH"), url, token))
            {
                req.Content = new StringContent(json, Encoding.UTF8, "application/json");
                using (var resp = await Http.SendAsync(req, ct).ConfigureAwait(false))
                {
                    var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                        throw new InvalidOperationException(
                            "GitHub aggiornamento descrizione fallito (" + (int)resp.StatusCode + "): " + Truncate(text));
                    var dto = JsonSerializer.Deserialize<RepoDto>(text);
                    if (dto == null || string.IsNullOrWhiteSpace(dto.CloneUrl))
                        throw new InvalidOperationException("Risposta GitHub descrizione inattesa.");
                    return ToInfo(dto);
                }
            }
        }

        /// <summary>Imposta visibilità pubblico/privato (PATCH private).</summary>
        public async Task<RepoInfo> SetVisibilityAsync(
            string token,
            string owner,
            string name,
            bool isPrivate,
            CancellationToken ct)
        {
            token = (token ?? "").Trim();
            owner = (owner ?? "").Trim();
            name = (name ?? "").Trim();
            if (string.IsNullOrWhiteSpace(token))
                throw new InvalidOperationException("Personal Access Token assente.");
            if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(name))
                throw new InvalidOperationException("Owner/nome repository mancanti.");

            var url = "https://api.github.com/repos/" + Uri.EscapeDataString(owner)
                      + "/" + Uri.EscapeDataString(name);
            var payload = new { @private = isPrivate };
            var json = JsonSerializer.Serialize(payload);
            using (var req = NewRequest(new HttpMethod("PATCH"), url, token))
            {
                req.Content = new StringContent(json, Encoding.UTF8, "application/json");
                using (var resp = await Http.SendAsync(req, ct).ConfigureAwait(false))
                {
                    var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                        throw new InvalidOperationException(
                            "GitHub cambio visibilità fallito (" + (int)resp.StatusCode + "): " + Truncate(text));
                    var dto = JsonSerializer.Deserialize<RepoDto>(text);
                    if (dto == null || string.IsNullOrWhiteSpace(dto.CloneUrl))
                        throw new InvalidOperationException("Risposta GitHub visibilità inattesa.");
                    return ToInfo(dto);
                }
            }
        }

        public async Task DeleteRepoAsync(
            string token,
            string owner,
            string name,
            CancellationToken ct)
        {
            token = (token ?? "").Trim();
            owner = (owner ?? "").Trim();
            name = (name ?? "").Trim();
            if (string.IsNullOrWhiteSpace(token))
                throw new InvalidOperationException("Personal Access Token assente.");
            if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(name))
                throw new InvalidOperationException("Owner/nome repository mancanti.");

            var url = "https://api.github.com/repos/" + Uri.EscapeDataString(owner)
                      + "/" + Uri.EscapeDataString(name);
            using (var req = NewRequest(HttpMethod.Delete, url, token))
            using (var resp = await Http.SendAsync(req, ct).ConfigureAwait(false))
            {
                if (resp.StatusCode == System.Net.HttpStatusCode.NoContent
                    || resp.StatusCode == System.Net.HttpStatusCode.OK)
                    return;
                var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                throw new InvalidOperationException(
                    "GitHub eliminazione repo fallita (" + (int)resp.StatusCode + "): " + Truncate(text));
            }
        }

        public static string ResolveToken(GitConnection connection)
        {
            if (connection == null) return "";
            return (connection.PersonalAccessToken ?? "").Trim();
        }

        public static string ResolveTokenFromProfile(GitConfig git)
        {
            if (git == null) return "";
            var store = GitConnectionStore.Instance;
            if (store != null && !string.IsNullOrWhiteSpace(git.ConnectionId))
            {
                var t = store.ResolvePersonalAccessToken(git.ConnectionId);
                if (!string.IsNullOrWhiteSpace(t)) return t.Trim();
            }
            var prefs = PreferencesStore.Instance;
            if (prefs != null && prefs.Current != null
                && !string.IsNullOrWhiteSpace(prefs.Current.GitPersonalAccessToken))
                return prefs.Current.GitPersonalAccessToken.Trim();
            return "";
        }

        public static string BuildHttpsCloneUrl(string owner, string repoName)
        {
            owner = (owner ?? "").Trim();
            repoName = (repoName ?? "").Trim();
            if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(repoName))
                return "";
            return "https://github.com/" + owner + "/" + repoName + ".git";
        }

        public static void ParseOwnerRepo(string fullNameOrUrl, out string owner, out string repo)
        {
            owner = "";
            repo = "";
            var text = (fullNameOrUrl ?? "").Trim();
            if (string.IsNullOrWhiteSpace(text)) return;
            if (text.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                text = text.Substring(0, text.Length - 4);
            var idx = text.IndexOf("github.com", StringComparison.OrdinalIgnoreCase);
            if (idx >= 0)
            {
                var rest = text.Substring(idx + "github.com".Length).TrimStart(':', '/');
                var parts = rest.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    owner = parts[0].Trim();
                    repo = parts[1].Trim().TrimEnd('/');
                }
                return;
            }
            var slash = text.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (slash.Length >= 2)
            {
                owner = slash[0].Trim();
                repo = slash[1].Trim();
            }
        }

        private static RepoInfo ToInfo(RepoDto dto)
        {
            return new RepoInfo
            {
                Name = dto.Name ?? "",
                FullName = dto.FullName ?? "",
                HtmlUrl = dto.HtmlUrl ?? "",
                CloneUrl = dto.CloneUrl ?? "",
                SshUrl = dto.SshUrl ?? "",
                Private = dto.Private,
                DefaultBranch = string.IsNullOrWhiteSpace(dto.DefaultBranch) ? "main" : dto.DefaultBranch,
                Description = dto.Description ?? ""
            };
        }

        private static HttpRequestMessage NewRequest(HttpMethod method, string url, string token)
        {
            var req = new HttpRequestMessage(method, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("token", token);
            req.Headers.UserAgent.Add(new ProductInfoHeaderValue("NetPublisher", "1.0"));
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            return req;
        }

        private static string Truncate(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            text = text.Replace("\r", " ").Replace("\n", " ").Trim();
            return text.Length <= 280 ? text : text.Substring(0, 280) + "…";
        }
    }
}
