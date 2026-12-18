using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NetPublisher.Models;
using NetPublisher.UI;

namespace NetPublisher.Services
{
    public sealed class WorkflowService
    {
        private readonly GitPublishService _gitPublish = new GitPublishService();
        private readonly GitHubReleaseService _gitHubRelease = new GitHubReleaseService();
        private readonly ConnectionStore _connections = new ConnectionStore();

        /// <summary>Invia la cartella Pubblicato in FTP, senza pubblicare il progetto.</summary>
        public async Task RunFtpAsync(
            SolutionProfile profile,
            FtpConfig ftp,
            string ftpLabel,
            string forcedMode,
            ProcessProgress progress,
            Action<string> log,
            CancellationToken ct)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (ftp == null) throw new ArgumentNullException(nameof(ftp));
            var label = string.IsNullOrWhiteSpace(ftpLabel) ? "FTP" : ftpLabel;
            ftp.TransferMode = NormalizeMode(forcedMode);
            if (!DistributePreview.PublishFolderHasFiles(profile))
                throw new InvalidOperationException(
                    "Cartella Pubblicato vuota o assente. Usa Pubblica.");
            progress.Begin("Distribuisci " + label);
            try
            {
                PublishDirection.EnsureUploadOnly(profile);
                ftp.TransferMode = NormalizeMode(forcedMode);
                if (!string.Equals(ftp.Direction, PublishDirection.UploadOnly, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(label + ": solo UploadOnly (client → server).");
                var publishDir = LocalPublishService.ResolveFtpLocalDirectory(profile, ftp);
                if (!Directory.Exists(publishDir) ||
                    PublishFilterService.ListPublishFiles(publishDir, ftp.ExcludePatterns).Length == 0)
                    throw new InvalidOperationException(
                        "Nessun file nella cartella Pubblicato. Usa Pubblica.");
                if (!ftp.Enabled)
                    log?.Invoke(label + " non abilitato nel profilo: esecuzione manuale comunque.");
                log?.Invoke(label + ": locale " + publishDir);
                log?.Invoke(label + ": remoto " + (string.IsNullOrWhiteSpace(ftp.RemotePath) ? "/" : ftp.RemotePath));
                await Task.Run(() =>
                    ExecuteFtpTransfer(profile, ftp, label, publishDir, progress, log, 0, 100), ct).ConfigureAwait(false);
                await LogOrphansAsync(profile, label, log, ct).ConfigureAwait(false);
                progress.EndSuccess(label + ": upload completato");
            }
            catch (OperationCanceledException)
            {
                progress.EndFailure(label + " annullato");
                throw;
            }
            catch (Exception ex)
            {
                progress.EndFailure(UI.OperationCoordinator.FormatExceptionMessage(ex));
                throw;
            }
        }

        /// <summary>Invia i sorgenti git (commit e push), senza la Release.</summary>
        public async Task RunGitSourcesAsync(
            SolutionProfile profile,
            ProcessProgress progress,
            Action<string> log,
            CancellationToken ct)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            progress.Begin("Distribuisci sorgenti");
            try
            {
                PublishDirection.EnsureUploadOnly(profile);
                log?.Invoke("========== Distribuisci sorgenti (svuota e ripubblica: orphan + force push) ==========");
                await _gitPublish.PublishAsync(profile, progress, log, ct, 0, 100).ConfigureAwait(false);
                progress.EndSuccess("Sorgenti distribuite");
            }
            catch (OperationCanceledException)
            {
                progress.EndFailure("Distribuzione annullata");
                throw;
            }
            catch (Exception ex)
            {
                progress.EndFailure(UI.OperationCoordinator.FormatExceptionMessage(ex));
                throw;
            }
        }

        /// <summary>Crea la GitHub Release dallo ZIP della cartella Pubblicato, senza i sorgenti.</summary>
        public async Task RunGitReleaseAsync(
            SolutionProfile profile,
            ProcessProgress progress,
            Action<string> log,
            CancellationToken ct)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (!DistributePreview.PublishFolderHasFiles(profile))
                throw new InvalidOperationException(
                    "Cartella Pubblicato vuota o assente. Usa Pubblica.");
            progress.Begin("Distribuisci Release");
            try
            {
                PublishDirection.EnsureUploadOnly(profile);
                log?.Invoke("========== Distribuisci Release (svuota e ripubblica: file non compressi) ==========");
                await _gitHubRelease.EnsureReadyForReleaseAsync(profile, sourcesInSameRun: false, log, ct)
                    .ConfigureAwait(false);
                await _gitHubRelease.PublishAsync(profile, progress, log, ct, 0, 100).ConfigureAwait(false);
                progress.EndSuccess("Release distribuita");
            }
            catch (OperationCanceledException)
            {
                progress.EndFailure("Distribuzione annullata");
                throw;
            }
            catch (Exception ex)
            {
                progress.EndFailure(UI.OperationCoordinator.FormatExceptionMessage(ex));
                throw;
            }
        }

        /// <summary>
        /// Distribuisci GitHub secondo i flag Sorgenti / Release del profilo.
        /// Se entrambi sono spuntati: prima sorgenti, poi Release.
        /// </summary>
        public async Task RunGitDistributeAsync(
            SolutionProfile profile,
            ProcessProgress progress,
            Action<string> log,
            CancellationToken ct)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (profile.Git == null)
                throw new InvalidOperationException("Configurazione Git assente nel profilo.");
            PublishDirection.EnsureUploadOnly(profile);

            var runSources = profile.Git.WantsSources();
            var runRelease = profile.Git.WantsRelease();
            if (!runSources && !runRelease)
                throw new InvalidOperationException(
                    "Spunta almeno una voce: Sorgenti e/o Release.");

            if (runRelease && !DistributePreview.PublishFolderHasFiles(profile))
                throw new InvalidOperationException(
                    "Release richiesta ma cartella Pubblicato vuota o assente. Usa Pubblica, oppure togli la spunta Release.");

            var parts = new System.Collections.Generic.List<string>();
            if (runSources) parts.Add("sorgenti");
            if (runRelease) parts.Add("Release");
            progress.Begin("Distribuisci GitHub");
            try
            {
                log?.Invoke("========== Distribuisci GitHub (" + string.Join(" + ", parts) + ") ==========");
                if (runRelease)
                    await _gitHubRelease.EnsureReadyForReleaseAsync(profile, runSources, log, ct).ConfigureAwait(false);
                if (runSources && runRelease)
                {
                    await _gitPublish.PublishAsync(profile, progress, log, ct, 0, 55).ConfigureAwait(false);
                    await _gitHubRelease.PublishAsync(profile, progress, log, ct, 55, 100).ConfigureAwait(false);
                    progress.EndSuccess("GitHub: sorgenti e Release");
                }
                else if (runSources)
                {
                    await _gitPublish.PublishAsync(profile, progress, log, ct, 0, 100).ConfigureAwait(false);
                    progress.EndSuccess("GitHub: solo sorgenti");
                }
                else
                {
                    await _gitHubRelease.PublishAsync(profile, progress, log, ct, 0, 100).ConfigureAwait(false);
                    progress.EndSuccess("GitHub: solo Release");
                }
            }
            catch (OperationCanceledException)
            {
                progress.EndFailure("Distribuisci GitHub annullato");
                throw;
            }
            catch (Exception ex)
            {
                progress.EndFailure(UI.OperationCoordinator.FormatExceptionMessage(ex));
                throw;
            }
        }

        /// <summary>Compatibilità: stesso comportamento di <see cref="RunGitDistributeAsync"/>.</summary>
        public Task RunGitFullAsync(
            SolutionProfile profile,
            ProcessProgress progress,
            Action<string> log,
            CancellationToken ct)
        {
            return RunGitDistributeAsync(profile, progress, log, ct);
        }

        /// <summary>Copia i file di Pubblicato nella cartella o share indicata.</summary>
        public async Task RunCopyAsync(
            SolutionProfile profile,
            ProcessProgress progress,
            Action<string> log,
            CancellationToken ct)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            var destinations = SolutionProfile.ListCopyPaths(profile);
            if (destinations.Count == 0)
                throw new InvalidOperationException("Imposta almeno una cartella di Copia Locale.");
            if (!DistributePreview.PublishFolderHasFiles(profile))
                throw new InvalidOperationException(
                    "Cartella Pubblicato vuota o assente. Usa Pubblica.");
            progress.Begin("Distribuisci Copia");
            try
            {
                var src = LocalPublishService.GetPublishDirectory(profile);
                var destCount = destinations.Count;
                for (var i = 0; i < destCount; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var dest = destinations[i];
                    var rangeStart = destCount == 1 ? 0 : (i * 100) / destCount;
                    var rangeEnd = destCount == 1 ? 100 : ((i + 1) * 100) / destCount;
                    log?.Invoke("Copia: " + src + " → " + dest);
                    var target = dest;
                    await Task.Run(
                            () => CopyPublishFolder(src, target, profile, progress, log, rangeStart, rangeEnd),
                            ct)
                        .ConfigureAwait(false);
                }
                progress.EndSuccess("Copia completata (" + destinations.Count + ")");
            }
            catch (OperationCanceledException)
            {
                progress.EndFailure("Copia annullata");
                throw;
            }
            catch (Exception ex)
            {
                progress.EndFailure(UI.OperationCoordinator.FormatExceptionMessage(ex));
                throw;
            }
        }

        /// <summary>Invia la cartella Pubblicato alle destinazioni abilitate, senza pubblicare.</summary>
        public async Task RunFullWorkflowAsync(SolutionProfile profile, ProcessProgress progress, Action<string> log, CancellationToken ct)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            PublishDirection.EnsureUploadOnly(profile);
            var runFtp = profile.Ftp != null && profile.Ftp.Enabled && profile.IsShowTabCompleto();
            var runFtpZip = profile.FtpZip != null && profile.FtpZip.Enabled && profile.IsShowTabCompresso();
            var runGit = profile.Git != null && profile.Git.Enabled && profile.IsShowTabGit();
            var runSources = runGit && profile.Git.WantsSources();
            var runRelease = runGit && profile.Git.WantsRelease();
            var runCopy = profile.IsShowTabCopia() && SolutionProfile.ListCopyPaths(profile).Count > 0;
            var needsFolder = runFtp || runFtpZip || runRelease || runCopy;
            if (needsFolder && !DistributePreview.PublishFolderHasFiles(profile))
                throw new InvalidOperationException(
                    "Cartella Pubblicato vuota o assente. Usa Pubblica.");
            var parts = new System.Collections.Generic.List<string>();
            if (runFtp) parts.Add("Completo");
            if (runFtpZip) parts.Add("Compresso");
            if (runSources) parts.Add("sorgenti");
            if (runRelease) parts.Add("Release");
            if (runCopy) parts.Add("Copia");
            if (parts.Count == 0)
            {
                progress.Begin("Distribuisci");
                log?.Invoke("Nessun target abilitato o tab nascosto (Copia Locale, Completo, Compresso, Git).");
                progress.EndSuccess("Nessuna operazione");
                return;
            }
            log?.Invoke("Distribuisci: stessi metodi dei bottoni tab → " + string.Join(" → ", parts));
            try
            {
                progress.Begin("Distribuisci");
                if (runRelease)
                    await _gitHubRelease.EnsureReadyForReleaseAsync(profile, runSources, log, ct).ConfigureAwait(false);
                if (needsFolder)
                    log?.Invoke("========== Distribuisci: invio cartella Pubblicato ==========");
                if (runFtp)
                    await RunFtpAsync(profile, profile.Ftp, "Completo", FtpTransferMode.Full, progress, log, ct).ConfigureAwait(false);
                if (runFtpZip)
                    await RunFtpAsync(profile, profile.FtpZip, "Compresso", FtpTransferMode.Zip, progress, log, ct).ConfigureAwait(false);
                if (runSources)
                    await RunGitSourcesAsync(profile, progress, log, ct).ConfigureAwait(false);
                if (runRelease)
                    await RunGitReleaseAsync(profile, progress, log, ct).ConfigureAwait(false);
                if (runCopy)
                    await RunCopyAsync(profile, progress, log, ct).ConfigureAwait(false);
                log?.Invoke("========== Distribuisci completato (" + parts.Count + " target) ==========");
            }
            catch (OperationCanceledException)
            {
                if (progress != null && progress.IsBusy)
                    progress.EndFailure("Distribuisci annullato");
                throw;
            }
        }

        private static string NormalizeMode(string mode)
        {
            if (string.Equals(mode, FtpTransferMode.Zip, StringComparison.OrdinalIgnoreCase))
                return FtpTransferMode.Zip;
            return FtpTransferMode.Full;
        }

        private void ExecuteFtpTransfer(
            SolutionProfile profile,
            FtpConfig ftp,
            string label,
            string publishDir,
            ProcessProgress progress,
            Action<string> log,
            int globalStart,
            int globalEnd)
        {
            if (ftp == null) throw new ArgumentNullException(nameof(ftp));
            var resolved = _connections.ResolveForUpload(ftp);
            var mode = NormalizeMode(resolved.TransferMode);
            resolved.TransferMode = mode;
            log?.Invoke(label + " upload unidirezionale client → server (mode: " + mode + ").");
            if (!string.IsNullOrWhiteSpace(resolved.ConnectionId))
                log?.Invoke(label + ": connessione host " + resolved.Host + " (profilo connessione).");
            if (ZipPackageService.WantsZip(mode))
            {
                var code = SoftStoreProductPackageFtp.ResolveProductCode(profile);
                var zipName = SoftStoreHelper.Publishing.ProductPackagePublishing.ZipFileNameFor(code);
                // Compressione enumerata in statusbar/progressbar, poi upload zip+manifest.
                var span = Math.Max(1, globalEnd - globalStart);
                var afterZip = globalStart + (span * 40) / 100;
                if (afterZip <= globalStart) afterZip = Math.Min(globalEnd, globalStart + 1);
                var zipPath = ZipPackageService.CreateZipFromPublishNamed(
                    profile, resolved, publishDir, zipName, log, progress, globalStart, afterZip);
                try
                {
                    SoftStoreProductPackageFtp.UploadZipAndManifest(
                        resolved,
                        zipPath,
                        code,
                        progress,
                        log,
                        afterZip,
                        globalEnd,
                        label);
                }
                finally
                {
                    ZipPackageService.TryDeleteWorkingZip(zipPath, log);
                }
            }
            else
            {
                var snapshotKey = BuildSnapshotKey(profile, label, mode);
                FtpUploadService.UploadDirectory(
                    resolved,
                    publishDir,
                    progress,
                    log,
                    globalStart,
                    globalEnd,
                    label,
                    snapshotKey);
            }

            // Memorizza la data massima dei file pubblicati per rilevare variazioni locali successive.
            var localMax = PublishFreshnessStore.GetLocalPublishMaxUtc(publishDir, ftp.ExcludePatterns);
            if (localMax != null)
                PublishFreshnessStore.RememberPublishedMax(profile.SolutionName, localMax.Value);
        }

        private async Task LogOrphansAsync(SolutionProfile profile, string label, Action<string> log, CancellationToken ct)
        {
            try
            {
                var mode = string.Equals(label, "Compresso", StringComparison.OrdinalIgnoreCase)
                    ? OrphanCleanupMode.Compresso
                    : OrphanCleanupMode.Completo;
                var scan = await new OrphanCleanupService(_connections).ScanAsync(profile, mode, log, ct).ConfigureAwait(false);
                var count = scan != null && scan.Items != null ? scan.Items.Count : 0;
                log?.Invoke(label + ": orfani sul server " + count + ". Nessuna cancellazione: usa Verifica Oggetti Orfani.");
                if (scan == null || scan.Items == null) return;
                var shown = 0;
                foreach (var item in scan.Items)
                {
                    if (shown >= 12) break;
                    log?.Invoke("  orfano: " + (string.IsNullOrWhiteSpace(item.Percorso) ? item.Nome : item.Percorso));
                    shown++;
                }
                if (count > shown)
                    log?.Invoke("  … altri " + (count - shown));
            }
            catch (Exception ex)
            {
                log?.Invoke(label + ": verifica orfani non eseguita: " + ex.Message);
            }
        }

        private static void CopyPublishFolder(
            string source,
            string destination,
            SolutionProfile profile,
            ProcessProgress progress,
            Action<string> log,
            int globalStart,
            int globalEnd)
        {
            var excludes = profile != null && profile.Ftp != null ? profile.Ftp.ExcludePatterns : null;
            var files = PublishFilterService.ListPublishFiles(source, excludes);
            progress?.BeginTransfer("Copia Locale", files.Length, globalStart, globalEnd);
            progress?.ReportPhase(globalStart, "Copia Locale" + Environment.NewLine + destination);
            foreach (var file in files)
            {
                var relative = PublishFilterService.GetRelativePath(source, file);
                var target = Path.Combine(destination, relative);
                var folder = Path.GetDirectoryName(target);
                if (!string.IsNullOrWhiteSpace(folder))
                    Directory.CreateDirectory(folder);
                File.Copy(file, target, true);
                log?.Invoke("copy  " + relative);
                progress?.ReportFile(relative);
            }
            progress?.EndTransfer("Copia completata → " + destination + " (" + files.Length + " file)");
        }

        private static string BuildSnapshotKey(SolutionProfile profile, string label, string mode)
        {
            var name = profile != null ? (profile.SolutionName ?? "") : "";
            if (string.IsNullOrWhiteSpace(name)) name = "default";
            var tabId = NetPublisherDb.TabItemIdFromMode(mode);
            return NetPublisherDb.BuildSnapshotKey(name, tabId, label);
        }
    }
}
