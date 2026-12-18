using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FluentFTP;
using NetPublisher.Models;
using NetPublisher.UI;
using SoftStoreHelper.Publishing;
using FtpProfile = NetPublisher.Models.FtpConfig;

namespace NetPublisher.Services
{
    public sealed class OrphanCleanupService
    {
        private readonly ConnectionStore _connections;
        private readonly GitHubReleaseService _gitHub = new GitHubReleaseService();
        private readonly FtpFileManagerService _ftpFiles = new FtpFileManagerService();

        public OrphanCleanupService(ConnectionStore connections)
        {
            _connections = connections ?? throw new ArgumentNullException(nameof(connections));
        }

        public Task<OrphanScanResult> ScanAsync(SolutionProfile profile, string mode, Action<string> log, CancellationToken ct)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            var kind = NormalizeMode(mode);
            if (string.Equals(kind, OrphanCleanupMode.Git, StringComparison.OrdinalIgnoreCase))
                return ScanGitAsync(profile, log, ct);
            return Task.Run(() => ScanFtp(profile, kind, log), ct);
        }

        public Task DeleteAsync(SolutionProfile profile, string mode, IList<OrphanItem> selected, Action<string> log, CancellationToken ct)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (selected == null || selected.Count == 0)
                throw new InvalidOperationException("Nessun elemento selezionato.");
            var kind = NormalizeMode(mode);
            if (string.Equals(kind, OrphanCleanupMode.Git, StringComparison.OrdinalIgnoreCase))
                return DeleteGitAsync(profile, selected, log, ct);
            return Task.Run(() => DeleteFtp(profile, kind, selected, log), ct);
        }

        private OrphanScanResult ScanFtp(SolutionProfile profile, string mode, Action<string> log)
        {
            var ftp = ResolveFtp(profile, mode);
            var remoteRoot = FtpConnection.NormalizeRemotePath(ftp.RemotePath);
            if (remoteRoot == "/")
                throw new InvalidOperationException(
                    "Percorso remoto non può essere la root '/'. Imposta una cartella specifica del pacchetto.");
            var result = new OrphanScanResult
            {
                Mode = mode,
                Destinazione = ftp.Host + remoteRoot
            };
            HashSet<string> expectedFiles;
            HashSet<string> expectedDirs;
            List<string> excludes;
            if (string.Equals(mode, OrphanCleanupMode.Compresso, StringComparison.OrdinalIgnoreCase))
            {
                var code = SoftStoreProductPackageFtp.ResolveProductCode(profile);
                var zipName = ProductPackagePublishing.ZipFileNameFor(code);
                expectedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    zipName,
                    ProductPackagePublishing.ManifestFileName
                };
                expectedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                excludes = NormalizeExcludes(ftp.ExcludePatterns);
                result.Attesi = expectedFiles.Count;
                result.Criterio = "Compresso: attesi " + zipName + " e " + ProductPackagePublishing.ManifestFileName
                    + " in " + remoteRoot + ". Escludi rispettati.";
            }
            else
            {
                var publishDir = LocalPublishService.GetPublishDirectory(profile);
                var locals = PublishFilterService.ListPublishFiles(publishDir, ftp.ExcludePatterns);
                if (locals.Length == 0)
                    throw new InvalidOperationException(
                        "Nessun file nel pacchetto locale. Usa Pubblica.");
                expectedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                expectedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var local in locals)
                {
                    var relative = PublishFilterService.GetRelativePath(publishDir, local).Replace('\\', '/').Trim('/');
                    if (relative.Length == 0) continue;
                    expectedFiles.Add(relative);
                    AddParentDirs(expectedDirs, relative);
                }
                excludes = NormalizeExcludes(ftp.ExcludePatterns);
                result.Attesi = expectedFiles.Count;
                result.Criterio = "Completo: attesi " + expectedFiles.Count + " file della cartella Publish"
                    + " sotto " + remoteRoot + ". Escludi rispettati.";
            }
            log?.Invoke(mode + ": ricerca orfani su " + result.Destinazione + "…");
            using (var client = FtpUploadService.CreateClient(ftp))
            {
                client.Connect();
                try
                {
                    if (!client.DirectoryExists(remoteRoot))
                    {
                        result.Criterio += " Cartella remota assente.";
                        log?.Invoke(mode + ": cartella remota assente " + remoteRoot);
                        return result;
                    }
                    CollectFtpOrphans(client, remoteRoot, remoteRoot, expectedFiles, expectedDirs, excludes, result.Items);
                }
                finally
                {
                    if (client.IsConnected) client.Disconnect();
                }
            }
            result.Items = result.Items
                .OrderByDescending(i => i.IsDirectory)
                .ThenBy(i => i.Percorso, StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var item in result.Items)
                item.Selezionato = true;
            log?.Invoke(mode + ": trovati " + result.Items.Count + " orfani (preselezionati).");
            return result;
        }

        private void DeleteFtp(SolutionProfile profile, string mode, IList<OrphanItem> selected, Action<string> log)
        {
            var ftp = ResolveFtp(profile, mode);
            var remoteRoot = FtpConnection.NormalizeRemotePath(ftp.RemotePath);
            if (remoteRoot == "/")
                throw new InvalidOperationException("Percorso remoto non può essere la root '/'.");
            var toDelete = PruneCoveredBySelectedDirectory(selected);
            var items = toDelete.Select(o => new FtpExplorerItem
            {
                Name = o.Nome,
                FullPath = o.Percorso,
                IsDirectory = o.IsDirectory,
                Size = o.Dimensione
            }).ToList();
            log?.Invoke(mode + ": eliminazione " + items.Count + " orfani da " + ftp.Host + remoteRoot + "…");
            _ftpFiles.Delete(ftp, items, null);
            log?.Invoke(mode + ": eliminati " + items.Count + " orfani.");
        }

        private async Task<OrphanScanResult> ScanGitAsync(SolutionProfile profile, Action<string> log, CancellationToken ct)
        {
            log?.Invoke("Git: elenco release GitHub…");
            var releases = await _gitHub.ListReleasesAsync(profile, ct).ConfigureAwait(false);
            var result = new OrphanScanResult
            {
                Mode = OrphanCleanupMode.Git,
                Attesi = releases.Count == 0 ? 0 : 1,
                Destinazione = DescribeGitDest(profile)
            };
            if (releases.Count == 0)
            {
                result.Criterio = "Git: nessuna release sul repository. Niente da ripulire.";
                return result;
            }
            var keep = releases
                .OrderByDescending(r => r.PublishedAt ?? r.CreatedAt ?? DateTimeOffset.MinValue)
                .First();
            result.Criterio = "Git: si conserva la release più recente ("
                + (string.IsNullOrWhiteSpace(keep.TagName) ? keep.Name : keep.TagName)
                + "). Le altre sono orfane.";
            foreach (var rel in releases)
            {
                if (rel.Id == keep.Id) continue;
                var tag = string.IsNullOrWhiteSpace(rel.TagName) ? rel.Name : rel.TagName;
                var item = new OrphanItem
                {
                    Selezionato = true,
                    Percorso = string.IsNullOrWhiteSpace(rel.HtmlUrl) ? tag : rel.HtmlUrl,
                    Nome = tag,
                    IsDirectory = false,
                    Dimensione = rel.AssetBytes,
                    Motivo = "Release precedente (conservata: "
                        + (string.IsNullOrWhiteSpace(keep.TagName) ? keep.Name : keep.TagName) + ")",
                    GitReleaseId = rel.Id,
                    GitTagName = rel.TagName ?? ""
                };
                result.Items.Add(item);
            }
            log?.Invoke("Git: trovate " + result.Items.Count + " release orfane (preselezionate).");
            return result;
        }

        private async Task DeleteGitAsync(SolutionProfile profile, IList<OrphanItem> selected, Action<string> log, CancellationToken ct)
        {
            var n = 0;
            foreach (var item in selected)
            {
                if (item == null || item.GitReleaseId <= 0) continue;
                ct.ThrowIfCancellationRequested();
                await _gitHub.DeleteReleaseAsync(profile, item.GitReleaseId, item.GitTagName, log, ct).ConfigureAwait(false);
                n++;
            }
            log?.Invoke("Git: eliminate " + n + " release orfane.");
        }

        private FtpProfile ResolveFtp(SolutionProfile profile, string mode)
        {
            FtpProfile src = null;
            if (string.Equals(mode, OrphanCleanupMode.Compresso, StringComparison.OrdinalIgnoreCase))
                src = profile.FtpZip;
            else
                src = profile.Ftp;
            if (src == null)
                throw new InvalidOperationException("Configurazione FTP " + mode + " assente.");
            var resolved = _connections.ResolveForUpload(src);
            if (string.IsNullOrWhiteSpace(resolved.Host) || string.IsNullOrWhiteSpace(resolved.Username))
                throw new InvalidOperationException(
                    "FTP non configurato: seleziona una connessione salvata (menu Connessioni).");
            return resolved;
        }

        private static void CollectFtpOrphans(
            FtpClient client,
            string remoteRoot,
            string currentDir,
            HashSet<string> expectedFiles,
            HashSet<string> expectedDirs,
            List<string> excludes,
            List<OrphanItem> orphans)
        {
            FtpListItem[] listing;
            try
            {
                listing = client.GetListing(currentDir) ?? Array.Empty<FtpListItem>();
            }
            catch
            {
                return;
            }
            foreach (var raw in listing)
            {
                if (raw == null) continue;
                var name = (raw.Name ?? "").Trim();
                if (name.Length == 0 || name == "." || name == "..") continue;
                var path = NormalizeListedPath(currentDir, raw);
                var relative = GetRelativeFromRemoteRoot(remoteRoot, path);
                if (IsExcluded(relative, name, excludes))
                    continue;
                if (raw.Type == FtpObjectType.Directory)
                {
                    if (IsExpectedDirectory(relative, expectedDirs, expectedFiles))
                        CollectFtpOrphans(client, remoteRoot, path, expectedFiles, expectedDirs, excludes, orphans);
                    else
                    {
                        orphans.Add(new OrphanItem
                        {
                            Selezionato = true,
                            Percorso = path,
                            Nome = name,
                            IsDirectory = true,
                            Motivo = "Cartella assente dal pacchetto"
                        });
                    }
                }
                else if (raw.Type == FtpObjectType.File)
                {
                    if (expectedFiles.Contains(relative))
                        continue;
                    orphans.Add(new OrphanItem
                    {
                        Selezionato = true,
                        Percorso = path,
                        Nome = name,
                        IsDirectory = false,
                        Dimensione = raw.Size < 0 ? 0 : raw.Size,
                        Motivo = "File assente dal pacchetto"
                    });
                }
            }
        }

        private static bool IsExpectedDirectory(string relative, HashSet<string> expectedDirs, HashSet<string> expectedFiles)
        {
            if (string.IsNullOrWhiteSpace(relative)) return true;
            if (expectedDirs.Contains(relative)) return true;
            var prefix = relative.TrimEnd('/') + "/";
            return expectedFiles.Any(f => f.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        }

        private static void AddParentDirs(HashSet<string> dirs, string relativeFile)
        {
            var parts = relativeFile.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length <= 1) return;
            var current = "";
            for (var i = 0; i < parts.Length - 1; i++)
            {
                current = current.Length == 0 ? parts[i] : current + "/" + parts[i];
                dirs.Add(current);
            }
        }

        private static List<OrphanItem> PruneCoveredBySelectedDirectory(IList<OrphanItem> selected)
        {
            var dirs = selected
                .Where(i => i != null && i.IsDirectory && !string.IsNullOrWhiteSpace(i.Percorso))
                .Select(i => FtpConnection.NormalizeRemotePath(i.Percorso))
                .ToList();
            var keep = new List<OrphanItem>();
            foreach (var item in selected)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.Percorso)) continue;
                var path = FtpConnection.NormalizeRemotePath(item.Percorso);
                var covered = dirs.Any(d =>
                    !string.Equals(d, path, StringComparison.OrdinalIgnoreCase)
                    && (path.StartsWith(d + "/", StringComparison.OrdinalIgnoreCase)));
                if (covered) continue;
                keep.Add(item);
            }
            return keep
                .OrderBy(i => i.IsDirectory)
                .ThenByDescending(i => (i.Percorso ?? "").Length)
                .ToList();
        }

        private static List<string> NormalizeExcludes(IEnumerable<string> patterns)
        {
            if (patterns == null) return new List<string>();
            return patterns
                .Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(p => p.Trim().Replace('\\', '/'))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private static bool IsExcluded(string relativePath, string fileName, List<string> excludes)
        {
            if (excludes == null || excludes.Count == 0) return false;
            relativePath = (relativePath ?? "").Replace('\\', '/').Trim('/');
            fileName = fileName ?? "";
            return excludes.Any(p =>
                PublishFilterService.MatchGlob(relativePath, p)
                || PublishFilterService.MatchGlob(fileName, p)
                || (!string.IsNullOrEmpty(relativePath)
                    && PublishFilterService.MatchGlob(relativePath + "/", p)));
        }

        private static string NormalizeListedPath(string parent, FtpListItem item)
        {
            if (item != null && !string.IsNullOrWhiteSpace(item.FullName))
            {
                var full = item.FullName.Trim().Replace('\\', '/');
                if (!full.StartsWith("/")) full = "/" + full;
                return FtpConnection.NormalizeRemotePath(full);
            }
            var name = item != null ? (item.Name ?? "").Trim() : "";
            if (parent == "/") return FtpConnection.NormalizeRemotePath("/" + name.TrimStart('/'));
            return FtpConnection.NormalizeRemotePath(parent.TrimEnd('/') + "/" + name.TrimStart('/'));
        }

        private static string GetRelativeFromRemoteRoot(string remoteRoot, string remotePath)
        {
            var root = (remoteRoot ?? "/").Replace('\\', '/').TrimEnd('/');
            var path = (remotePath ?? "").Replace('\\', '/');
            if (root == "" || root == "/")
                return path.TrimStart('/');
            if (path.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase))
                return path.Substring(root.Length + 1);
            if (string.Equals(path, root, StringComparison.OrdinalIgnoreCase))
                return "";
            return path.TrimStart('/');
        }

        private static string DescribeGitDest(SolutionProfile profile)
        {
            var url = profile != null && profile.Git != null ? (profile.Git.RemoteUrl ?? "").Trim() : "";
            return string.IsNullOrWhiteSpace(url) ? "GitHub Releases" : url;
        }

        private static string NormalizeMode(string mode)
        {
            if (string.Equals(mode, OrphanCleanupMode.Compresso, StringComparison.OrdinalIgnoreCase)
                || string.Equals(mode, FtpTransferMode.Zip, StringComparison.OrdinalIgnoreCase))
                return OrphanCleanupMode.Compresso;
            if (string.Equals(mode, OrphanCleanupMode.Git, StringComparison.OrdinalIgnoreCase))
                return OrphanCleanupMode.Git;
            return OrphanCleanupMode.Completo;
        }
    }
}
