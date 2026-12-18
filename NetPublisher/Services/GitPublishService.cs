using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using NetPublisher.Models;
using NetPublisher.UI;

namespace NetPublisher.Services
{
    public sealed class GitRepoState
    {
        public string RepositoryPath { get; set; } = "";
        public bool HasGit { get; set; }
        public bool HasRemote { get; set; }
        public string RemoteName { get; set; } = "origin";
        public string RemoteUrl { get; set; } = "";
        public string Branch { get; set; } = "";
        public bool IsClean { get; set; } = true;
        public string Summary { get; set; } = "";
    }

    public sealed class GitPublishService
    {
        private bool _gitCommandRetriedAfterRecovery;
        private bool _safeDirectoryEnsured;
        private GitConfig _gitAuthContext;

        // Probe / EnsureRemote / UpdateBeforePush: args fissi (non in preferenze).
        private const string InternalRevParseHead = "rev-parse --abbrev-ref HEAD";
        private const string InternalRemoteGetUrl = "remote get-url {remote}";
        private const string InternalRemoteSetUrl = "remote set-url {remote} {url}";
        private const string InternalRemoteAdd = "remote add {remote} {url}";
        private const string InternalStatusPorcelain = "status --porcelain";
        private const string InternalFetchPrune = "fetch --prune --no-tags {remote} {branch}";
        private const string InternalPullFf = "pull --ff-only {remote} {branch}";
        private const string InternalPullRebase = "pull --rebase {remote} {branch}";
        private const string InternalPullMerge = "pull --no-rebase {remote} {branch}";
        private const string InternalShowRefHeads = "show-ref --verify --quiet refs/heads/{branch}";
        private const string InternalShowRefRemotes = "show-ref --verify --quiet refs/remotes/{remote}/{branch}";
        private const string InternalRevListBehind = "rev-list --count HEAD..{remote}/{branch}";
        private const string InternalCheckout = "checkout {branch}";
        private const string InternalCheckoutB = "checkout -B {branch}";
        private const string InternalCheckoutBFrom = "checkout -B {branch} {startPoint}";
        private const string InternalInit = "init";

        /// <summary>Sale dalla solution/cartella finché trova .git; altrimenti cartella solution.</summary>
        /// <summary>
        /// Repository Git = cartella della Path soluzione (.sln/.slnx), non un percorso indipendente.
        /// </summary>
        public static string SuggestRepositoryPath(string solutionPath)
        {
            if (string.IsNullOrWhiteSpace(solutionPath))
                return "";
            var path = solutionPath.Trim();
            try
            {
                if (File.Exists(path))
                {
                    var dir = Path.GetDirectoryName(path);
                    return string.IsNullOrWhiteSpace(dir) ? "" : Path.GetFullPath(dir);
                }
                if (Directory.Exists(path))
                    return Path.GetFullPath(path);
                var parent = Path.GetDirectoryName(path);
                if (!string.IsNullOrWhiteSpace(parent))
                    return Path.GetFullPath(parent);
            }
            catch
            {
                /* path malformato */
            }
            return path;
        }

        public static string FindGitRoot(string startDirectory)
        {
            if (string.IsNullOrWhiteSpace(startDirectory)) return "";
            var dir = new DirectoryInfo(Path.GetFullPath(startDirectory));
            while (dir != null)
            {
                var git = Path.Combine(dir.FullName, ".git");
                if (Directory.Exists(git) || File.Exists(git))
                    return dir.FullName;
                dir = dir.Parent;
            }
            return "";
        }

        public static bool IsGitRepository(string repoPath)
        {
            if (string.IsNullOrWhiteSpace(repoPath) || !Directory.Exists(repoPath)) return false;
            var git = Path.Combine(Path.GetFullPath(repoPath), ".git");
            return Directory.Exists(git) || File.Exists(git);
        }

        public async Task<GitRepoState> ProbeAsync(SolutionProfile profile, Action<string> log, CancellationToken ct)
        {
            var git = RequireGitConfig(profile);
            var repoPath = ResolveRepoPath(profile);
            var state = new GitRepoState
            {
                RepositoryPath = repoPath,
                RemoteName = string.IsNullOrWhiteSpace(git.RemoteName) ? "origin" : git.RemoteName.Trim()
            };
            if (string.IsNullOrWhiteSpace(repoPath) || !Directory.Exists(repoPath))
            {
                state.Summary = "Cartella repository assente";
                return state;
            }
            state.HasGit = IsGitRepository(repoPath);
            if (!state.HasGit)
            {
                state.Summary = "Nessun repository Git (.git mancante)";
                return state;
            }
            var gitExe = GitLocator.GetGitPath();
            _safeDirectoryEnsured = false;
            await EnsureSafeDirectoryForRepoAsync(gitExe, repoPath, log, ct).ConfigureAwait(false);
            var branch = await TryRunGitAsync(gitExe, repoPath, GitCmd(InternalRevParseHead), log, ct).ConfigureAwait(false);
            if (branch.Success)
                state.Branch = (branch.Output ?? "").Trim();
            var remoteUrl = await TryRunGitAsync(
                gitExe, repoPath, GitCmd(InternalRemoteGetUrl, "remote", Quote(state.RemoteName)), log, ct).ConfigureAwait(false);
            if (remoteUrl.Success)
            {
                state.HasRemote = true;
                state.RemoteUrl = (remoteUrl.Output ?? "").Trim();
            }
            var status = await TryRunGitAsync(gitExe, repoPath, GitCmd(InternalStatusPorcelain), log, ct).ConfigureAwait(false);
            if (status.Success)
                state.IsClean = string.IsNullOrWhiteSpace(status.Output);
            var recoveryPlan = await GitRepoAutoRecovery.AnalyzeAsync(
                GitLocator.GetGitPath(), repoPath, profile.Git, log, ct).ConfigureAwait(false);
            state.Summary = "Git ok"
                + (state.HasRemote ? " · remote " + state.RemoteName : " · senza remote")
                + (string.IsNullOrWhiteSpace(state.Branch) ? "" : " · " + state.Branch)
                + (state.IsClean ? " · pulito" : " · modifiche locali")
                + (recoveryPlan.RequiresAction ? " · ⚠ correzione consigliata" : "");
            return state;
        }

        public async Task InitAsync(SolutionProfile profile, ProcessProgress progress, Action<string> log, CancellationToken ct)
        {
            var git = RequireGitConfig(profile);
            var repoPath = ResolveRepoPath(profile);
            if (string.IsNullOrWhiteSpace(repoPath))
                throw new InvalidOperationException("Imposta il percorso Repository.");
            progress?.Begin("Git init");
            progress?.Report(10, "Verifica cartella…");
            if (!Directory.Exists(repoPath))
            {
                Directory.CreateDirectory(repoPath);
                log?.Invoke("Cartella repository creata: " + repoPath);
            }
            var gitExe = GitLocator.GetGitPath();
            log?.Invoke("Git: " + gitExe);
            _safeDirectoryEnsured = false;
            if (IsGitRepository(repoPath))
            {
                await EnsureSafeDirectoryForRepoAsync(gitExe, repoPath, log, ct).ConfigureAwait(false);
                log?.Invoke("Repository già inizializzato: " + repoPath);
            }
            else
            {
                progress?.Report(40, "git init (script)…");
                await RunGitScriptAsync(
                    gitExe, repoPath, CmdPrefs().GitScriptInit, EmptyVars(),
                    log, ct, softFailCommit: false, softFailAll: false).ConfigureAwait(false);
                log?.Invoke("Repository inizializzato: " + repoPath);
                await EnsureSafeDirectoryForRepoAsync(gitExe, repoPath, log, ct).ConfigureAwait(false);
            }
            git.RepositoryPath = Path.GetFullPath(repoPath);
            if (!string.IsNullOrWhiteSpace(git.RemoteUrl))
            {
                progress?.Report(70, "Configurazione remote…");
                await EnsureRemoteAsync(gitExe, repoPath, git, log, ct).ConfigureAwait(false);
            }
            if (!string.IsNullOrWhiteSpace(git.Branch))
            {
                progress?.Report(85, "Branch…");
                await TryRunGitAsync(gitExe, repoPath,
                    GitCmd(InternalCheckoutB, "branch", Quote(git.Branch.Trim())), log, ct).ConfigureAwait(false);
            }
            progress?.Report(100, "Init completato");
            progress?.EndSuccess("Git init completato");
        }

        /// <summary>Rimuove .git dalla cartella repository (i file del progetto restano).</summary>
        public Task RemoveAsync(SolutionProfile profile, ProcessProgress progress, Action<string> log, CancellationToken ct)
        {
            RequireGitConfig(profile);
            var repoPath = ResolveRepoPath(profile);
            if (string.IsNullOrWhiteSpace(repoPath) || !Directory.Exists(repoPath))
                throw new DirectoryNotFoundException("Cartella repository non trovata: " + repoPath);
            progress?.Begin("Git remove");
            progress?.Report(20, "Verifica .git…");
            var gitPath = Path.Combine(Path.GetFullPath(repoPath), ".git");
            if (!Directory.Exists(gitPath) && !File.Exists(gitPath))
                throw new InvalidOperationException("Nessun repository Git da rimuovere in: " + repoPath);
            ct.ThrowIfCancellationRequested();
            progress?.Report(60, "Eliminazione .git…");
            log?.Invoke("Rimozione Git: " + gitPath);
            if (Directory.Exists(gitPath))
            {
                NormalizeAttributesRecursive(gitPath);
                Directory.Delete(gitPath, true);
            }
            else if (File.Exists(gitPath))
            {
                File.SetAttributes(gitPath, FileAttributes.Normal);
                File.Delete(gitPath);
            }
            log?.Invoke("Repository Git rimosso da: " + Path.GetFullPath(repoPath));
            progress?.Report(100, "Git rimosso");
            progress?.EndSuccess("Git rimosso (.git eliminato)");
            return Task.CompletedTask;
        }

        private static void NormalizeAttributesRecursive(string root)
        {
            foreach (var file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(file, FileAttributes.Normal); }
                catch { /* best effort */ }
            }
            foreach (var dir in Directory.GetDirectories(root, "*", SearchOption.AllDirectories))
            {
                try { File.SetAttributes(dir, FileAttributes.Normal); }
                catch { /* best effort */ }
            }
            try { File.SetAttributes(root, FileAttributes.Normal); }
            catch { /* best effort */ }
        }

        public async Task ConfigureRemoteAsync(SolutionProfile profile, ProcessProgress progress, Action<string> log, CancellationToken ct)
        {
            var git = RequireGitConfig(profile);
            var repoPath = RequireExistingGitRepo(profile);
            if (string.IsNullOrWhiteSpace(git.RemoteUrl))
                throw new InvalidOperationException("Imposta l'URL remoto.");
            progress?.Begin("Git remote");
            var gitExe = GitLocator.GetGitPath();
            _safeDirectoryEnsured = false;
            await EnsureSafeDirectoryForRepoAsync(gitExe, repoPath, log, ct).ConfigureAwait(false);
            progress?.Report(40, "Aggiornamento remote…");
            await EnsureRemoteAsync(gitExe, repoPath, git, log, ct).ConfigureAwait(false);
            progress?.Report(100, "Remote ok");
            progress?.EndSuccess("Remote configurato");
        }

        public async Task UpdateAsync(SolutionProfile profile, ProcessProgress progress, Action<string> log, CancellationToken ct)
        {
            var git = RequireGitConfig(profile);
            var repoPath = RequireExistingGitRepo(profile);
            var remote = string.IsNullOrWhiteSpace(git.RemoteName) ? "origin" : git.RemoteName.Trim();
            var branch = string.IsNullOrWhiteSpace(git.Branch) ? "main" : git.Branch.Trim();
            progress?.Begin("Git aggiorna");
            var gitExe = GitLocator.GetGitPath();
            _gitCommandRetriedAfterRecovery = false;
            _safeDirectoryEnsured = false;
            await EnsureSafeDirectoryForRepoAsync(gitExe, repoPath, log, ct).ConfigureAwait(false);
            await EnsureGitRepositoryReadyAsync(gitExe, repoPath, git, log, ct).ConfigureAwait(false);
            progress?.Report(30, "checkout branch…");
            await EnsureBranchAsync(gitExe, repoPath, remote, branch, git, log, ct).ConfigureAwait(false);
            progress?.Report(50, "script Aggiorna…");
            var vars = CommandTemplateResolver.Dict(
                "remote", Quote(remote),
                "branch", Quote(branch));
            await RunGitScriptAsync(
                gitExe, repoPath, CmdPrefs().GitScriptUpdate, vars,
                log, ct, softFailCommit: false, softFailAll: false).ConfigureAwait(false);
            progress?.Report(100, "Aggiornato");
            progress?.EndSuccess("Git aggiornato da " + remote + "/" + branch);
        }

        public async Task StatusAsync(SolutionProfile profile, ProcessProgress progress, Action<string> log, CancellationToken ct)
        {
            RequireGitConfig(profile);
            var repoPath = ResolveRepoPath(profile);
            progress?.Begin("Git stato");
            progress?.Report(20, "Lettura…");
            var state = await ProbeAsync(profile, log, ct).ConfigureAwait(false);
            log?.Invoke("Repository: " + state.RepositoryPath);
            log?.Invoke("Has .git: " + state.HasGit);
            log?.Invoke("Branch: " + (string.IsNullOrWhiteSpace(state.Branch) ? "(n/d)" : state.Branch));
            log?.Invoke("Remote: " + (state.HasRemote ? state.RemoteName + " → " + state.RemoteUrl : "(assente)"));
            log?.Invoke("Working tree: " + (state.IsClean ? "pulito" : "con modifiche"));
            if (state.HasGit && Directory.Exists(repoPath))
            {
                var gitExe = GitLocator.GetGitPath();
                await RunGitScriptAsync(
                    gitExe, repoPath, CmdPrefs().GitScriptStatus, EmptyVars(),
                    log, ct, softFailCommit: false, softFailAll: true).ConfigureAwait(false);
            }
            progress?.Report(100, state.Summary);
            progress?.EndSuccess(state.Summary);
        }

        /// <summary>
        /// Pubblicazione Git stile GitHub empty repo:
        /// README (prima, obbligatorio) → init (se serve) → remote → commit/push.
        /// </summary>
        public async Task PublishAsync(
            SolutionProfile profile,
            ProcessProgress progress,
            Action<string> log,
            CancellationToken ct,
            int rangeStart = 0,
            int rangeEnd = 100)
        {
            var git = RequireGitConfig(profile);
            var span = Math.Max(1, rangeEnd - rangeStart);
            Func<int, int> map = local => rangeStart + local * span / 100;
            var repoPath = ResolveRepoPath(profile);
            if (string.IsNullOrWhiteSpace(repoPath))
                throw new InvalidOperationException("Imposta il percorso Repository nella scheda Git.");
            if (!Directory.Exists(repoPath))
            {
                Directory.CreateDirectory(repoPath);
                log?.Invoke("Cartella repository creata: " + repoPath);
            }
            repoPath = Path.GetFullPath(repoPath);
            git.RepositoryPath = repoPath;

            // 0) README: usa i file già su disco (generazione AI solo da Gestisci README).
            progress?.ReportGlobal(map(2), "README…");
            log?.Invoke("========== README (file su disco) ==========");
            EnsureReadmeForPublish(profile, repoPath, log);

            // 0b) .gitignore: evita che «git add .» fallisca su .vs/ (file bloccati da Visual Studio).
            progress?.ReportGlobal(map(5), "Git: .gitignore…");
            EnsureDotNetGitIgnore(repoPath, log);

            progress?.ReportGlobal(map(8), "Git: verifica…");
            var gitExe = GitLocator.GetGitPath();
            log?.Invoke("Git: " + gitExe);
            _gitCommandRetriedAfterRecovery = false;
            _safeDirectoryEnsured = false;
            if (IsGitRepository(repoPath))
            {
                await EnsureSafeDirectoryForRepoAsync(gitExe, repoPath, log, ct).ConfigureAwait(false);
                await EnsureGitRepositoryReadyAsync(gitExe, repoPath, git, log, ct).ConfigureAwait(false);
            }
            var remote = string.IsNullOrWhiteSpace(git.RemoteName) ? "origin" : git.RemoteName.Trim();
            var branch = string.IsNullOrWhiteSpace(git.Branch) ? "main" : git.Branch.Trim();
            var remoteUrl = (git.RemoteUrl ?? "").Trim();
            if (string.IsNullOrWhiteSpace(remoteUrl))
                throw new InvalidOperationException("Imposta l'URL remoto (scheda Git).");

            // 1) git init (se non inizializzato) — costante interna, non lo script Init
            if (!IsGitRepository(repoPath))
            {
                progress?.ReportGlobal(map(12), "Git: init…");
                await RunGitAsync(gitExe, repoPath, GitCmd(InternalInit), log, ct).ConfigureAwait(false);
                log?.Invoke("Repository inizializzato: " + repoPath);
                // init può riuscire anche con owner diverso; i comandi successivi no → safe.directory subito.
                await EnsureSafeDirectoryForRepoAsync(gitExe, repoPath, log, ct).ConfigureAwait(false);
            }
            else
                log?.Invoke("Repository già inizializzato: " + repoPath);

            // 2) remote, poi sempre svuota e ripubblica (niente orfani sul branch)
            progress?.ReportPhase(map(15), "Git: remote…");
            await EnsureRemoteAsync(gitExe, repoPath, git, log, ct).ConfigureAwait(false);

            progress?.ReportPhase(map(25), "Git: svuota e ripubblica…");
            var commitMessage = ResolveCommitMessage(
                git, profile, "", DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            await CleanRepublishSourcesAsync(
                gitExe, repoPath, remote, branch, commitMessage,
                progress, map(30), map(99), log, ct).ConfigureAwait(false);
            log?.Invoke("Git: sorgenti ripubblicate su " + remote + "/" + branch + " (svuota e ripubblica).");
            progress?.ReportGlobal(map(100), "Git: trasferimento completato");
        }

        /// <summary>
        /// Svuota il branch remoto e ripubblica l'albero corrente:
        /// orphan commit + add -A + force push (niente file orfani da pubblicazioni precedenti).
        /// </summary>
        private async Task CleanRepublishSourcesAsync(
            string gitExe,
            string repoPath,
            string remote,
            string branch,
            string commitMessage,
            ProcessProgress progress,
            int pushRangeStart,
            int pushRangeEnd,
            Action<string> log,
            CancellationToken ct)
        {
            var orphan = "np-clean-" + Guid.NewGuid().ToString("N").Substring(0, 12);
            log?.Invoke("Git: svuota e ripubblica — nuovo albero («" + orphan + "»)…");

            // Nuova storia senza i file rimossi in passato (evita orfani sul remoto).
            await RunGitAsync(gitExe, repoPath, "checkout --orphan " + Quote(orphan), log, ct)
                .ConfigureAwait(false);
            // Pulisce l'indice da eventuali residui prima di aggiungere tutto.
            await TryRunGitAsync(gitExe, repoPath, "rm -r --cached -f .", log, ct).ConfigureAwait(false);
            await RunGitAsync(gitExe, repoPath, "add -A", log, ct).ConfigureAwait(false);

            var msg = string.IsNullOrWhiteSpace(commitMessage) ? "Publish" : commitMessage.Trim();
            var commit = await TryRunGitAsync(
                gitExe, repoPath, "commit -m " + Quote(msg), log, ct).ConfigureAwait(false);
            if (!commit.Success)
            {
                // Nessun file da pubblicare (tutto ignorato?): non forzare un branch vuoto sul remoto.
                throw new InvalidOperationException(
                    "git commit fallito dopo svuota e ripubblica — nessun sorgente da pubblicare "
                    + "(controlla .gitignore e la cartella repository).\n"
                    + (string.IsNullOrWhiteSpace(commit.Output) ? "" : commit.Output.Trim()));
            }

            await RunGitAsync(gitExe, repoPath, "branch -M " + Quote(branch), log, ct).ConfigureAwait(false);
            log?.Invoke("Git: force push di " + remote + "/" + branch + " (sostituisce il contenuto remoto)…");
            await RunGitPushWithProgressAsync(
                gitExe,
                repoPath,
                "push -f --progress " + Quote(remote) + " " + Quote(branch),
                progress,
                pushRangeStart,
                pushRangeEnd,
                log,
                ct).ConfigureAwait(false);
        }

        /// <summary>Fetch solo del branch (più veloce), pull solo se siamo dietro.</summary>
        private async Task UpdateBeforePushAsync(
            string gitExe, string repoPath, string remote, string branch, GitConfig git, Action<string> log, CancellationToken ct)
        {
            log?.Invoke("Git: aggiornamento da " + remote + "/" + branch + " prima del trasferimento…");
            var fetch = await TryRunGitAsync(
                gitExe, repoPath,
                GitCmd(InternalFetchPrune, "remote", Quote(remote), "branch", Quote(branch)),
                log, ct).ConfigureAwait(false);
            if (!fetch.Success)
            {
                // Repo GitHub vuoto / branch non ancora creato: normale al primo push.
                if (LooksLikeMissingRemoteRef(fetch.Output))
                {
                    log?.Invoke("Git: branch remoto assente — primo push, pull saltato.");
                    await EnsureBranchAsync(gitExe, repoPath, remote, branch, git, log, ct).ConfigureAwait(false);
                    return;
                }
                var detail = string.IsNullOrWhiteSpace(fetch.Output)
                    ? ("exit " + fetch.ExitCode)
                    : RedactSecrets(fetch.Output.Trim());
                throw new InvalidOperationException(
                    "git " + GitCmd(InternalFetchPrune, "remote", Quote(remote), "branch", Quote(branch))
                    + " fallito: " + detail);
            }
            await EnsureBranchAsync(gitExe, repoPath, remote, branch, git, log, ct).ConfigureAwait(false);
            var remoteRef = await TryRunGitAsync(
                gitExe, repoPath,
                GitCmd(InternalShowRefRemotes, "remote", remote, "branch", branch),
                log, ct).ConfigureAwait(false);
            if (!remoteRef.Success)
            {
                log?.Invoke("Git: branch remoto assente — primo push, pull saltato.");
                return;
            }
            var behind = await TryRunGitAsync(
                gitExe, repoPath,
                GitCmd(InternalRevListBehind, "remote", remote, "branch", branch),
                log, ct).ConfigureAwait(false);
            int behindCount = 0;
            var behindText = (behind.Output ?? "").TrimEnd().TrimStart();
            if (behind.Success
                && int.TryParse(behindText, out behindCount)
                && behindCount <= 0)
            {
                log?.Invoke("Git: già allineato con " + remote + "/" + branch + " — pull saltato.");
                return;
            }
            try
            {
                await RunGitAsync(
                    gitExe, repoPath,
                    GitCmd(InternalPullFf, "remote", Quote(remote), "branch", Quote(branch)),
                    log, ct).ConfigureAwait(false);
                log?.Invoke("Git: aggiornato (fast-forward) da " + remote + "/" + branch + ".");
            }
            catch (Exception ex)
            {
                log?.Invoke("Git: fast-forward non possibile — " + ex.Message);
                var choice = AskDivergeChoice(remote, branch);
                if (choice == DivergeChoice.Cancel)
                    throw new OperationCanceledException("Trasferimento Git annullato: storie divergenti non allineate.");
                if (choice == DivergeChoice.Rebase)
                {
                    log?.Invoke("Git: allineamento con rebase…");
                    try
                    {
                        await RunGitAsync(
                            gitExe, repoPath,
                            GitCmd(InternalPullRebase, "remote", Quote(remote), "branch", Quote(branch)),
                            log, ct).ConfigureAwait(false);
                        log?.Invoke("Git: rebase completato da " + remote + "/" + branch + ".");
                    }
                    catch (Exception rebaseEx)
                    {
                        log?.Invoke("Git: rebase fallito — " + rebaseEx.Message);
                        if (await TryRecoverAndRetryPullAsync(
                            gitExe, repoPath, remote, branch, git, log, ct, useRebase: true).ConfigureAwait(false))
                            return;
                        throw new InvalidOperationException(
                            "Allineamento con rebase fallito (possibili conflitti). "
                            + "Risolvi in Visual Studio e riprova.\n\n" + rebaseEx.Message);
                    }
                }
                else
                {
                    log?.Invoke("Git: unione con merge…");
                    try
                    {
                        await RunGitAsync(
                            gitExe, repoPath,
                            GitCmd(InternalPullMerge, "remote", Quote(remote), "branch", Quote(branch)),
                            log, ct).ConfigureAwait(false);
                        log?.Invoke("Git: merge completato da " + remote + "/" + branch + ".");
                    }
                    catch (Exception mergeEx)
                    {
                        log?.Invoke("Git: merge fallito — " + mergeEx.Message);
                        if (await TryRecoverAndRetryPullAsync(
                            gitExe, repoPath, remote, branch, git, log, ct, useRebase: false).ConfigureAwait(false))
                            return;
                        throw new InvalidOperationException(
                            "Unione con merge fallita (possibili conflitti). "
                            + "Risolvi in Visual Studio e riprova.\n\n" + mergeEx.Message);
                    }
                }
            }
        }

        private enum DivergeChoice
        {
            Cancel = 0,
            Rebase = 1,
            Merge = 2
        }

        private enum UntrackedOverwriteChoice
        {
            Cancel = 0,
            KeepLocal = 1,
            UseRemote = 2
        }

        /// <summary>Dialogo chiaro in italiano: Allinea (rebase) / Unisci (merge) / Annulla.</summary>
        private static DivergeChoice AskDivergeChoice(string remote, string branch)
        {
            DivergeChoice choice = DivergeChoice.Cancel;
            void Show()
            {
                var dlg = new System.Windows.Window
                {
                    Title = "Storie Git divergenti",
                    Width = 520,
                    Height = 320,
                    WindowStartupLocation = System.Windows.WindowStartupLocation.CenterOwner,
                    ResizeMode = System.Windows.ResizeMode.NoResize,
                    ShowInTaskbar = false,
                    FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                    FontSize = 12
                };
                try
                {
                    if (System.Windows.Application.Current != null
                        && System.Windows.Application.Current.MainWindow != null
                        && System.Windows.Application.Current.MainWindow.IsLoaded)
                        dlg.Owner = System.Windows.Application.Current.MainWindow;
                }
                catch { /* owner best-effort */ }

                var root = new System.Windows.Controls.DockPanel { Margin = new System.Windows.Thickness(16) };
                var buttons = new System.Windows.Controls.StackPanel
                {
                    Orientation = System.Windows.Controls.Orientation.Horizontal,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                    Margin = new System.Windows.Thickness(0, 16, 0, 0)
                };
                System.Windows.Controls.DockPanel.SetDock(buttons, System.Windows.Controls.Dock.Bottom);

                var msg = new System.Windows.Controls.TextBlock
                {
                    TextWrapping = System.Windows.TextWrapping.Wrap,
                    Text =
                        "Il repository locale e «" + remote + "/" + branch + "» hanno storie diverse:\n"
                        + "non è possibile un aggiornamento semplice (fast-forward).\n\n"
                        + "Scegli come procedere:\n\n"
                        + "• Allinea (rebase) — ripone i tuoi commit locali sopra quelli del remoto (storia lineare).\n\n"
                        + "• Unisci (merge) — unisce le due storie con un commit di merge.\n\n"
                        + "• Annulla — interrompe il trasferimento senza modifiche."
                };

                var btnRebase = new System.Windows.Controls.Button
                {
                    Content = "Allinea (rebase)",
                    MinWidth = 140,
                    Height = 32,
                    Margin = new System.Windows.Thickness(0, 0, 8, 0),
                    IsDefault = true
                };
                var btnMerge = new System.Windows.Controls.Button
                {
                    Content = "Unisci (merge)",
                    MinWidth = 140,
                    Height = 32,
                    Margin = new System.Windows.Thickness(0, 0, 8, 0)
                };
                var btnCancel = new System.Windows.Controls.Button
                {
                    Content = "Annulla",
                    MinWidth = 100,
                    Height = 32,
                    IsCancel = true
                };
                btnRebase.Click += (s, e) => { choice = DivergeChoice.Rebase; dlg.DialogResult = true; };
                btnMerge.Click += (s, e) => { choice = DivergeChoice.Merge; dlg.DialogResult = true; };
                btnCancel.Click += (s, e) => { choice = DivergeChoice.Cancel; dlg.DialogResult = false; };
                buttons.Children.Add(btnRebase);
                buttons.Children.Add(btnMerge);
                buttons.Children.Add(btnCancel);
                root.Children.Add(buttons);
                root.Children.Add(msg);
                dlg.Content = root;
                dlg.ShowDialog();
            }

            var app = System.Windows.Application.Current;
            if (app != null && !app.Dispatcher.CheckAccess())
                app.Dispatcher.Invoke((Action)Show);
            else
                Show();
            return choice;
        }

        /// <summary>Dialogo: file non tracciati che il cambio branch sovrascriverebbe.</summary>
        private static UntrackedOverwriteChoice AskUntrackedOverwriteChoice(IList<string> paths)
        {
            UntrackedOverwriteChoice choice = UntrackedOverwriteChoice.Cancel;
            void Show()
            {
                var dlg = new System.Windows.Window
                {
                    Title = "File non tracciati da sistemare",
                    Width = 620,
                    Height = 380,
                    WindowStartupLocation = System.Windows.WindowStartupLocation.CenterOwner,
                    ResizeMode = System.Windows.ResizeMode.CanResizeWithGrip,
                    ShowInTaskbar = false,
                    FontFamily = new System.Windows.Media.FontFamily("Segoe UI"),
                    FontSize = 12
                };
                try
                {
                    if (System.Windows.Application.Current != null
                        && System.Windows.Application.Current.MainWindow != null
                        && System.Windows.Application.Current.MainWindow.IsLoaded)
                        dlg.Owner = System.Windows.Application.Current.MainWindow;
                }
                catch { /* owner best-effort */ }

                var root = new System.Windows.Controls.DockPanel { Margin = new System.Windows.Thickness(16) };
                var buttons = new System.Windows.Controls.StackPanel
                {
                    Orientation = System.Windows.Controls.Orientation.Horizontal,
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                    Margin = new System.Windows.Thickness(0, 12, 0, 0)
                };
                System.Windows.Controls.DockPanel.SetDock(buttons, System.Windows.Controls.Dock.Bottom);

                var msg = new System.Windows.Controls.TextBlock
                {
                    TextWrapping = System.Windows.TextWrapping.Wrap,
                    Text =
                        "Il cambio branch sovrascriverebbe file non tracciati presenti nella cartella:\n\n"
                        + "• " + string.Join("\n• ", paths)
                        + "\n\nCome procedere?\n\n"
                        + "• Conserva i file locali — li mette da parte, cambia branch e li ripristina: "
                        + "verranno aggiunti e pubblicati con il trasferimento.\n\n"
                        + "• Usa la versione del ramo remoto — sovrascrive i file locali con quelli del ramo "
                        + "(i contenuti locali andranno persi).\n\n"
                        + "• Annulla — interrompe il trasferimento."
                };

                var btnKeep = new System.Windows.Controls.Button
                {
                    Content = "Conserva i file locali",
                    MinWidth = 170,
                    Height = 32,
                    Margin = new System.Windows.Thickness(0, 0, 8, 0),
                    IsDefault = true
                };
                var btnRemote = new System.Windows.Controls.Button
                {
                    Content = "Usa versione remota",
                    MinWidth = 150,
                    Height = 32,
                    Margin = new System.Windows.Thickness(0, 0, 8, 0)
                };
                var btnCancel = new System.Windows.Controls.Button
                {
                    Content = "Annulla",
                    MinWidth = 100,
                    Height = 32,
                    IsCancel = true
                };
                btnKeep.Click += (s, e) => { choice = UntrackedOverwriteChoice.KeepLocal; dlg.DialogResult = true; };
                btnRemote.Click += (s, e) => { choice = UntrackedOverwriteChoice.UseRemote; dlg.DialogResult = true; };
                btnCancel.Click += (s, e) => { choice = UntrackedOverwriteChoice.Cancel; dlg.DialogResult = false; };
                buttons.Children.Add(btnKeep);
                buttons.Children.Add(btnRemote);
                buttons.Children.Add(btnCancel);
                root.Children.Add(buttons);
                root.Children.Add(msg);
                dlg.Content = root;
                dlg.ShowDialog();
            }

            var app = System.Windows.Application.Current;
            if (app != null && !app.Dispatcher.CheckAccess())
                app.Dispatcher.Invoke((Action)Show);
            else
                Show();
            return choice;
        }

        private async Task EnsureRemoteAsync(
            string gitExe, string repoPath, GitConfig git, Action<string> log, CancellationToken ct)
        {
            var remote = string.IsNullOrWhiteSpace(git.RemoteName) ? "origin" : git.RemoteName.Trim();
            var url = (git.RemoteUrl ?? "").Trim();
            if (string.IsNullOrWhiteSpace(url))
                throw new InvalidOperationException("URL remoto vuoto.");
            var existing = await TryRunGitAsync(gitExe, repoPath,
                GitCmd(InternalRemoteGetUrl, "remote", Quote(remote)), log, ct).ConfigureAwait(false);
            if (existing.Success)
                await RunGitAsync(gitExe, repoPath,
                    GitCmd(InternalRemoteSetUrl, "remote", Quote(remote), "url", Quote(url)), log, ct).ConfigureAwait(false);
            else
                await RunGitAsync(gitExe, repoPath,
                    GitCmd(InternalRemoteAdd, "remote", Quote(remote), "url", Quote(url)), log, ct).ConfigureAwait(false);
            log?.Invoke("Remote " + remote + " → " + url);
        }

        private async Task EnsureGitRepositoryReadyAsync(
            string gitExe, string repoPath, GitConfig git, Action<string> log, CancellationToken ct)
        {
            await GitRepoAutoRecovery.TryRecoverAsync(gitExe, repoPath, git, log, ct).ConfigureAwait(false);
        }

        /// <summary>
        /// Git 2.35+ rifiuta repo con owner diverso dall'utente corrente (es. SID di installazione Windows precedente).
        /// Aggiunge safe.directory per il path (come suggerito da Git) e ripete i comandi.
        /// </summary>
        private async Task EnsureSafeDirectoryForRepoAsync(
            string gitExe, string repoPath, Action<string> log, CancellationToken ct)
        {
            if (_safeDirectoryEnsured || string.IsNullOrWhiteSpace(repoPath) || !IsGitRepository(repoPath))
                return;
            var probe = await ProcessRunner.RunAsync(
                gitExe,
                "rev-parse --git-dir",
                repoPath,
                _ => { },
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["GIT_TERMINAL_PROMPT"] = "0" },
                ct).ConfigureAwait(false);
            if (probe.Success)
            {
                _safeDirectoryEnsured = true;
                return;
            }
            if (!LooksLikeDubiousOwnership(probe.Output))
                return;
            await AddSafeDirectoryAsync(gitExe, repoPath, probe.Output, log, ct).ConfigureAwait(false);
            _safeDirectoryEnsured = true;
        }

        private async Task<bool> TryRecoverDubiousOwnershipAsync(
            string gitExe, string repoPath, string gitOutput, Action<string> log, CancellationToken ct)
        {
            if (_safeDirectoryEnsured || !LooksLikeDubiousOwnership(gitOutput))
                return false;
            await AddSafeDirectoryAsync(gitExe, repoPath, gitOutput, log, ct).ConfigureAwait(false);
            _safeDirectoryEnsured = true;
            return true;
        }

        private static bool LooksLikeDubiousOwnership(string gitOutput)
        {
            if (string.IsNullOrWhiteSpace(gitOutput)) return false;
            if (gitOutput.IndexOf("dubious ownership", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
            // Messaggio Git: «owned by» + suggerimento safe.directory
            return gitOutput.IndexOf("owned by", StringComparison.OrdinalIgnoreCase) >= 0
                && gitOutput.IndexOf("safe.directory", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool LooksLikeMissingRemoteRef(string gitOutput)
        {
            if (string.IsNullOrWhiteSpace(gitOutput)) return false;
            return gitOutput.IndexOf("couldn't find remote ref", StringComparison.OrdinalIgnoreCase) >= 0
                || gitOutput.IndexOf("Could not find remote branch", StringComparison.OrdinalIgnoreCase) >= 0
                || gitOutput.IndexOf("no such ref", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private async Task AddSafeDirectoryAsync(
            string gitExe, string repoPath, string gitOutput, Action<string> log, CancellationToken ct)
        {
            var safePath = TryParseDubiousOwnershipPath(gitOutput) ?? NormalizeGitSafeDirectory(repoPath);
            if (string.IsNullOrWhiteSpace(safePath))
                throw new InvalidOperationException(
                    "Git ha segnalato dubious ownership ma non è stato possibile determinare il percorso safe.directory.");
            // config --global non deve usare la working dir del repo (stesso check ownership).
            var safeCwd = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (string.IsNullOrWhiteSpace(safeCwd) || !Directory.Exists(safeCwd))
                safeCwd = Path.GetTempPath();
            if (await IsSafeDirectoryConfiguredAsync(gitExe, safePath, safeCwd, ct).ConfigureAwait(false))
            {
                log?.Invoke("Git (NP): safe.directory già presente: " + safePath);
                return;
            }
            log?.Invoke("Git (NP): ownership diverso — aggiunta safe.directory: " + safePath);
            var args = "config --global --add safe.directory " + Quote(safePath);
            log?.Invoke("git " + args);
            var result = await ProcessRunner.RunAsync(
                gitExe,
                args,
                safeCwd,
                line =>
                {
                    if (!string.IsNullOrWhiteSpace(line)) log?.Invoke(line);
                },
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["GIT_TERMINAL_PROMPT"] = "0" },
                ct).ConfigureAwait(false);
            if (!result.Success)
            {
                var detail = string.IsNullOrWhiteSpace(result.Output)
                    ? ("exit " + result.ExitCode)
                    : result.Output.Trim();
                throw new InvalidOperationException(
                    "Impossibile aggiungere safe.directory per «" + safePath + "»: " + detail);
            }
        }

        private static async Task<bool> IsSafeDirectoryConfiguredAsync(
            string gitExe, string safePath, string safeCwd, CancellationToken ct)
        {
            var listed = await ProcessRunner.RunAsync(
                gitExe,
                "config --global --get-all safe.directory",
                safeCwd,
                _ => { },
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["GIT_TERMINAL_PROMPT"] = "0" },
                ct).ConfigureAwait(false);
            if (!listed.Success || string.IsNullOrWhiteSpace(listed.Output))
                return false;
            foreach (var line in listed.Output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (string.Equals(line.Trim(), safePath, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string TryParseDubiousOwnershipPath(string gitOutput)
        {
            if (string.IsNullOrWhiteSpace(gitOutput)) return null;
            // fatal: detected dubious ownership in repository at 'D:/path'
            var marker = "in repository at '";
            var idx = gitOutput.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;
            var start = idx + marker.Length;
            var end = gitOutput.IndexOf('\'', start);
            if (end <= start) return null;
            var path = gitOutput.Substring(start, end - start).Trim();
            return string.IsNullOrWhiteSpace(path) ? null : path.Replace('\\', '/');
        }

        private static string NormalizeGitSafeDirectory(string repoPath)
        {
            if (string.IsNullOrWhiteSpace(repoPath)) return "";
            try
            {
                return Path.GetFullPath(repoPath).Replace('\\', '/');
            }
            catch
            {
                return repoPath.Trim().Replace('\\', '/');
            }
        }

        private async Task TryRecoverAfterBlockedGitAsync(
            string gitExe, string repoPath, GitConfig git, string gitOutput, Action<string> log, CancellationToken ct)
        {
            if (_gitCommandRetriedAfterRecovery || !GitRepoAutoRecovery.LooksLikeBlockedIndexError(gitOutput))
                return;
            _gitCommandRetriedAfterRecovery = true;
            log?.Invoke("Git (NP): repository bloccato — tentativo correzione automatica…");
            await GitRepoAutoRecovery.TryRecoverAsync(gitExe, repoPath, git, log, ct).ConfigureAwait(false);
        }

        private async Task<bool> TryRecoverAndRetryPullAsync(
            string gitExe,
            string repoPath,
            string remote,
            string branch,
            GitConfig git,
            Action<string> log,
            CancellationToken ct,
            bool useRebase)
        {
            var recovered = await GitRepoAutoRecovery.TryRecoverAsync(gitExe, repoPath, git, log, ct).ConfigureAwait(false);
            if (!recovered) return false;
            var cmd = useRebase
                ? GitCmd(InternalPullRebase, "remote", Quote(remote), "branch", Quote(branch))
                : GitCmd(InternalPullMerge, "remote", Quote(remote), "branch", Quote(branch));
            await RunGitAsync(gitExe, repoPath, cmd, log, ct).ConfigureAwait(false);
            log?.Invoke("Git: allineamento riuscito dopo correzione automatica.");
            return true;
        }

        private async Task EnsureBranchAsync(
            string gitExe, string repoPath, string remote, string branch, GitConfig git, Action<string> log, CancellationToken ct)
        {
            var current = await TryRunGitAsync(gitExe, repoPath, GitCmd(InternalRevParseHead), log, ct).ConfigureAwait(false);
            if (current.Success &&
                string.Equals((current.Output ?? "").Trim(), branch, StringComparison.OrdinalIgnoreCase))
                return;
            var local = await TryRunGitAsync(gitExe, repoPath,
                GitCmd(InternalShowRefHeads, "branch", branch), log, ct).ConfigureAwait(false);
            if (local.Success)
            {
                await RunCheckoutWithRecoveryAsync(
                    gitExe, repoPath, GitCmd(InternalCheckout, "branch", Quote(branch)), git, log, ct).ConfigureAwait(false);
                return;
            }
            var remoteRef = await TryRunGitAsync(
                gitExe, repoPath, GitCmd(InternalShowRefRemotes, "remote", remote, "branch", branch), log, ct).ConfigureAwait(false);
            if (remoteRef.Success)
            {
                await RunCheckoutWithRecoveryAsync(
                    gitExe, repoPath,
                    GitCmd(InternalCheckoutBFrom, "branch", Quote(branch), "startPoint", Quote(remote + "/" + branch)),
                    git, log, ct).ConfigureAwait(false);
                return;
            }
            await RunCheckoutWithRecoveryAsync(
                gitExe, repoPath, GitCmd(InternalCheckoutB, "branch", Quote(branch)), git, log, ct).ConfigureAwait(false);
        }

        private async Task RunCheckoutWithRecoveryAsync(
            string gitExe, string repoPath, string checkoutArgs, GitConfig git, Action<string> log, CancellationToken ct)
        {
            try
            {
                await RunGitAsync(gitExe, repoPath, checkoutArgs, log, ct).ConfigureAwait(false);
            }
            catch (InvalidOperationException ex)
            {
                if (git == null) throw;
                var untracked = TryExtractUntrackedOverwritePaths(ex.Message);
                if (untracked.Count > 0)
                {
                    await ResolveUntrackedOverwriteAsync(
                        gitExe, repoPath, checkoutArgs, untracked, log, ct).ConfigureAwait(false);
                    return;
                }
                await TryRecoverAfterBlockedGitAsync(gitExe, repoPath, git, ex.Message, log, ct).ConfigureAwait(false);
                await RunGitAsync(gitExe, repoPath, checkoutArgs, log, ct).ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Git rifiuta «checkout -B branch startPoint» quando file non tracciati (es. README generati in locale)
        /// verrebbero sovrascritti dal cambio branch. Offre: conserva locale / usa remoto / annulla.
        /// </summary>
        private async Task ResolveUntrackedOverwriteAsync(
            string gitExe,
            string repoPath,
            string checkoutArgs,
            IList<string> paths,
            Action<string> log,
            CancellationToken ct)
        {
            var choice = AskUntrackedOverwriteChoice(paths);
            if (choice == UntrackedOverwriteChoice.Cancel)
                throw new OperationCanceledException(
                    "Trasferimento Git annullato: file non tracciati che verrebbero sovrascritti dal cambio branch: "
                    + string.Join(", ", paths));
            if (choice == UntrackedOverwriteChoice.UseRemote)
            {
                await RunGitAsync(gitExe, repoPath, ForceCheckoutArgs(checkoutArgs), log, ct).ConfigureAwait(false);
                log?.Invoke("Git (NP): file non tracciati sovrascritti con la versione del ramo remoto.");
                return;
            }
            // KeepLocal: mette da parte i file, cambia branch, poi li ripristina: vincono le versioni locali,
            // che lo script sorgenti aggiungerà/committerà/pusherà.
            var backups = new List<Tuple<string, string>>();
            try
            {
                foreach (var rel in paths)
                {
                    ct.ThrowIfCancellationRequested();
                    if (string.IsNullOrWhiteSpace(rel)) continue;
                    var full = SafeCombine(repoPath, rel);
                    if (full == null || !File.Exists(full)) continue;
                    var tmp = Path.Combine(Path.GetTempPath(), "NP_" + Guid.NewGuid().ToString("N") + Path.GetExtension(full));
                    File.Copy(full, tmp, true);
                    File.Delete(full);
                    backups.Add(Tuple.Create(rel, tmp));
                    log?.Invoke("Git (NP): file non tracciato messo da parte: " + rel);
                }
                await RunGitAsync(gitExe, repoPath, checkoutArgs, log, ct).ConfigureAwait(false);
                foreach (var b in backups)
                {
                    var full = SafeCombine(repoPath, b.Item1);
                    if (full == null || !File.Exists(b.Item2)) continue;
                    var dir = Path.GetDirectoryName(full);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.Copy(b.Item2, full, true);
                    log?.Invoke("Git (NP): ripristinata versione locale di " + b.Item1);
                }
            }
            finally
            {
                foreach (var b in backups)
                {
                    try { if (File.Exists(b.Item2)) File.Delete(b.Item2); }
                    catch { /* best effort */ }
                }
            }
        }

        /// <summary>Combina un path relativo git con la root repo, rifiutando percorsi fuori dalla cartella.</summary>
        private static string SafeCombine(string repoPath, string relative)
        {
            try
            {
                var root = Path.GetFullPath(repoPath);
                var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
                if (!full.StartsWith(root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                        StringComparison.OrdinalIgnoreCase))
                    return null;
                return full;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>«checkout …» → «checkout -f …» (sovrascrive i file non tracciati con la versione del branch).</summary>
        private static string ForceCheckoutArgs(string args)
        {
            var a = (args ?? "").TrimStart();
            if (a.StartsWith("checkout ", StringComparison.OrdinalIgnoreCase))
                return "checkout -f" + a.Substring("checkout".Length);
            return a;
        }

        /// <summary>Estrae i path dei file non tracciati dall'errore git «would be overwritten by checkout».</summary>
        private static IList<string> TryExtractUntrackedOverwritePaths(string message)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(message)) return result;
            const string marker = "untracked working tree files would be overwritten";
            var idx = message.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return result;
            var after = message.Substring(idx + marker.Length);
            foreach (var line in after.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var t = line;
                if (t[0] == '\t') t = t.Substring(1);
                else if (t[0] == ' ') t = t.TrimStart();
                else break;
                t = t.Trim();
                if (t.Length == 0) continue;
                if (t.StartsWith("Please move or remove", StringComparison.OrdinalIgnoreCase)) break;
                result.Add(t);
            }
            return result;
        }

        private async Task<bool> HasChangesAsync(
            string gitExe, string repoPath, Action<string> log, CancellationToken ct)
        {
            var result = await TryRunGitAsync(gitExe, repoPath, GitCmd(InternalStatusPorcelain), log, ct).ConfigureAwait(false);
            if (!result.Success)
                throw new InvalidOperationException("git status fallito (exit " + result.ExitCode + ").");
            return !string.IsNullOrWhiteSpace(result.Output);
        }

        private static IDictionary<string, string> EmptyVars()
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Esegue uno script preferenze: una riga = argomenti git (dopo sostituzione placeholder).
        /// </summary>
        private async Task RunGitScriptAsync(
            string gitExe,
            string repoPath,
            string script,
            IDictionary<string, string> vars,
            Action<string> log,
            CancellationToken ct,
            bool softFailCommit,
            bool softFailAll,
            ProcessProgress pushProgress = null,
            int pushRangeStart = 0,
            int pushRangeEnd = 100)
        {
            var lines = CommandScriptRunner.ParseLines(script);
            if (lines.Count == 0)
                throw new InvalidOperationException("Script Git vuoto nelle preferenze Comandi.");
            foreach (var template in lines)
            {
                ct.ThrowIfCancellationRequested();
                var args = CommandTemplateResolver.Resolve(template, vars).Trim();
                if (args.Length == 0) continue;
                var isPush = args.StartsWith("push", StringComparison.OrdinalIgnoreCase);
                var isCommit = args.StartsWith("commit", StringComparison.OrdinalIgnoreCase);
                if (isPush && pushProgress != null)
                {
                    await RunGitPushWithProgressAsync(
                        gitExe, repoPath, args, pushProgress, pushRangeStart, pushRangeEnd, log, ct)
                        .ConfigureAwait(false);
                    continue;
                }
                var isAdd = args.StartsWith("add ", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(args, "add", StringComparison.OrdinalIgnoreCase)
                            || args.StartsWith("add\t", StringComparison.OrdinalIgnoreCase);
                if (softFailAll || (softFailCommit && isCommit))
                {
                    var result = await TryRunGitAsync(gitExe, repoPath, args, log, ct).ConfigureAwait(false);
                    if (!result.Success && isCommit)
                        log?.Invoke("Git: commit saltato (nessuna modifica o già presente).");
                    continue;
                }
                try
                {
                    await RunGitAsync(gitExe, repoPath, args, log, ct).ConfigureAwait(false);
                }
                catch (InvalidOperationException ex) when (isAdd)
                {
                    throw new InvalidOperationException(
                        "git add fallito: i sorgenti non sono stati indicizzati.\n"
                        + "Spesso dipende da cartelle bloccate (.vs/). NetPublisher aggiorna il .gitignore; "
                        + "chiudi Visual Studio sulla solution e riprova Distribuisci.\n\n"
                        + ex.Message,
                        ex);
                }
            }
        }

        /// <summary>
        /// In Distribuisci non chiama l'AI: usa README.md / README.it.md già presenti
        /// (generati da GitHub → Gestisci README → Genera AI, o stub minimi se mancano).
        /// </summary>
        private static void EnsureReadmeForPublish(
            SolutionProfile profile,
            string repoPath,
            Action<string> log)
        {
            var pathEn = Path.Combine(repoPath, ReadmeAiService.FileNameEn);
            var pathIt = Path.Combine(repoPath, ReadmeAiService.FileNameIt);
            var name = string.IsNullOrWhiteSpace(profile?.SolutionName) ? "Solution" : profile.SolutionName.Trim();

            if (!File.Exists(pathEn) || !File.Exists(pathIt))
            {
                log?.Invoke("README assenti: creazione stub minimi (genera la relazione da Gestisci README → Genera AI).");
                ReadmeAiService.EnsureMinimalReadmeFiles(repoPath, name, log);
            }
            else
            {
                log?.Invoke("README da disco (nessuna generazione AI in distribuzione).");
            }

            if (ReadmeAiService.IsUnusableReadmeFile(pathEn) || ReadmeAiService.IsUnusableReadmeFile(pathIt))
                throw new InvalidOperationException(
                    "README.md / README.it.md non validi in " + repoPath
                    + ".\nApri GitHub → Gestisci README → Genera AI (o correggi a mano) e riprova.");
            log?.Invoke("README pronti per il push.");
        }

        /// <summary>
        /// Garantisce un .gitignore .NET minimo. Senza di esso «git add .» prova a indicizzare
        /// .vs/ (spesso bloccato da Visual Studio) e fallisce → commit saltato → solo README su GitHub.
        /// </summary>
        private static void EnsureDotNetGitIgnore(string repoPath, Action<string> log)
        {
            if (string.IsNullOrWhiteSpace(repoPath) || !Directory.Exists(repoPath))
                return;

            var required = new[]
            {
                ".vs/",
                ".vscode/",
                "bin/",
                "obj/",
                "packages/",
                "*.user",
                "*.suo",
                "*.userosscache",
                "TestResults/",
                "_build_check/",
                "BackupDati/"
            };

            var path = Path.Combine(repoPath, ".gitignore");
            var existing = "";
            if (File.Exists(path))
            {
                try { existing = File.ReadAllText(path); }
                catch { existing = ""; }
            }

            var missing = new List<string>();
            foreach (var line in required)
            {
                if (!GitIgnoreContains(existing, line))
                    missing.Add(line);
            }
            if (missing.Count == 0)
            {
                log?.Invoke("Git: .gitignore già presente (esclusioni .NET ok).");
                return;
            }

            var sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(existing))
            {
                sb.Append(existing.TrimEnd());
                sb.AppendLine();
                sb.AppendLine();
            }
            sb.AppendLine("# NetPublisher — esclusioni .NET (evita fallimento di git add su .vs/bin/obj)");
            foreach (var line in missing)
                sb.AppendLine(line);

            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
            log?.Invoke("Git: aggiornato .gitignore (+" + missing.Count + " regole: " + string.Join(", ", missing) + ").");
        }

        private static bool GitIgnoreContains(string content, string pattern)
        {
            if (string.IsNullOrWhiteSpace(pattern)) return true;
            if (string.IsNullOrWhiteSpace(content)) return false;
            var needle = pattern.Trim().TrimEnd('/');
            foreach (var raw in content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                var norm = line.TrimEnd('/');
                if (string.Equals(norm, needle, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(norm, "/" + needle, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(norm, "**/" + needle, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        private static string ResolveCommitMessage(GitConfig git, SolutionProfile profile, string version, string date)
        {
            var template = string.IsNullOrWhiteSpace(git.CommitMessageTemplate)
                ? "Deploy v{version} - {date}"
                : git.CommitMessageTemplate.Trim();
            var name = string.IsNullOrWhiteSpace(profile.SolutionName) ? "publish" : profile.SolutionName;
            return template
                .Replace("{version}", version)
                .Replace("{date}", date)
                .Replace("{name}", name);
        }

        private GitConfig RequireGitConfig(SolutionProfile profile)
        {
            if (profile == null) throw new ArgumentNullException(nameof(profile));
            if (profile.Git == null)
                throw new InvalidOperationException("Configurazione Git assente nel profilo.");
            _gitAuthContext = profile.Git;
            return profile.Git;
        }

        private static string ResolveRepoPath(SolutionProfile profile)
        {
            var git = profile.Git;
            var path = (git.RepositoryPath ?? "").Trim();
            if (string.IsNullOrWhiteSpace(path))
                path = SuggestRepositoryPath(profile.SolutionPath);
            return string.IsNullOrWhiteSpace(path) ? "" : Path.GetFullPath(path);
        }

        private static string RequireExistingGitRepo(SolutionProfile profile)
        {
            var repoPath = ResolveRepoPath(profile);
            if (string.IsNullOrWhiteSpace(repoPath) || !Directory.Exists(repoPath))
                throw new DirectoryNotFoundException("Repository Git non trovato: " + repoPath);
            if (!IsGitRepository(repoPath))
                throw new InvalidOperationException(
                    "La cartella non è un repository Git (manca .git). Usa «Init»: " + repoPath);
            return Path.GetFullPath(repoPath);
        }

        private static AppPreferences CmdPrefs()
        {
            return PreferencesStore.Instance != null && PreferencesStore.Instance.Current != null
                ? PreferencesStore.Instance.Current
                : AppPreferences.CreateDefault();
        }

        private static string GitCmd(string template, params string[] keyValues)
        {
            var t = string.IsNullOrWhiteSpace(template) ? "" : template;
            if (keyValues == null || keyValues.Length == 0)
                return t.Trim();
            return CommandTemplateResolver.Resolve(t, CommandTemplateResolver.Dict(keyValues)).Trim();
        }

        private static string Quote(string value)
        {
            if (value == null) return "\"\"";
            if (value.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return value;
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private static readonly Regex GitProgressRegex = new Regex(
            @"(?<phase>Compressing objects|Writing objects|Resolving deltas|Receiving objects):\s*(?<pct>\d+)%",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private async Task RunGitPushWithProgressAsync(
            string gitExe,
            string repoPath,
            string args,
            ProcessProgress progress,
            int rangeStart,
            int rangeEnd,
            Action<string> log,
            CancellationToken ct)
        {
            string logArgs;
            var effectiveArgs = ApplyGitTokenAuth(args, out logArgs);
            log?.Invoke("git " + logArgs);
            var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["GIT_TERMINAL_PROMPT"] = "0"
            };
            var result = await ProcessRunner.RunWithCrProgressAsync(
                gitExe,
                effectiveArgs,
                repoPath,
                line =>
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        log?.Invoke(RedactSecrets(line));
                },
                progressLine =>
                {
                    if (progress == null || string.IsNullOrWhiteSpace(progressLine)) return;
                    var m = GitProgressRegex.Match(progressLine);
                    if (!m.Success) return;
                    int pct;
                    if (!int.TryParse(m.Groups["pct"].Value, out pct)) return;
                    progress.ReportGitPushProgress(rangeStart, rangeEnd, m.Groups["phase"].Value, pct);
                },
                env,
                ct).ConfigureAwait(false);
            if (!result.Success
                && await TryRecoverDubiousOwnershipAsync(gitExe, repoPath, result.Output, log, ct).ConfigureAwait(false))
            {
                result = await ProcessRunner.RunWithCrProgressAsync(
                    gitExe,
                    effectiveArgs,
                    repoPath,
                    line =>
                    {
                        if (!string.IsNullOrWhiteSpace(line))
                            log?.Invoke(RedactSecrets(line));
                    },
                    progressLine =>
                    {
                        if (progress == null || string.IsNullOrWhiteSpace(progressLine)) return;
                        var m = GitProgressRegex.Match(progressLine);
                        if (!m.Success) return;
                        int pct;
                        if (!int.TryParse(m.Groups["pct"].Value, out pct)) return;
                        progress.ReportGitPushProgress(rangeStart, rangeEnd, m.Groups["phase"].Value, pct);
                    },
                    env,
                    ct).ConfigureAwait(false);
            }
            if (!result.Success)
            {
                var detail = string.IsNullOrWhiteSpace(result.Output)
                    ? ("exit " + result.ExitCode)
                    : RedactSecrets(result.Output.Trim());
                throw new InvalidOperationException("git " + logArgs + " fallito: " + detail);
            }
        }

        private Task<ProcessResult> RunGitAsync(
            string gitExe, string repoPath, string args, Action<string> log, CancellationToken ct)
        {
            return RunGitCoreAsync(gitExe, repoPath, args, log, ct, throwOnError: true);
        }

        private Task<ProcessResult> TryRunGitAsync(
            string gitExe, string repoPath, string args, Action<string> log, CancellationToken ct)
        {
            return RunGitCoreAsync(gitExe, repoPath, args, log, ct, throwOnError: false);
        }

        private async Task<ProcessResult> RunGitCoreAsync(
            string gitExe,
            string repoPath,
            string args,
            Action<string> log,
            CancellationToken ct,
            bool throwOnError)
        {
            string logArgs;
            var effectiveArgs = ApplyGitTokenAuth(args, out logArgs);
            log?.Invoke("git " + logArgs);
            var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["GIT_TERMINAL_PROMPT"] = "0"
            };
            var result = await ProcessRunner.RunAsync(gitExe, effectiveArgs, repoPath, line =>
            {
                if (!string.IsNullOrWhiteSpace(line))
                    log?.Invoke(RedactSecrets(line));
            }, env, ct).ConfigureAwait(false);
            if (!result.Success
                && await TryRecoverDubiousOwnershipAsync(gitExe, repoPath, result.Output, log, ct).ConfigureAwait(false))
            {
                result = await ProcessRunner.RunAsync(gitExe, effectiveArgs, repoPath, line =>
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        log?.Invoke(RedactSecrets(line));
                }, env, ct).ConfigureAwait(false);
            }
            if (throwOnError && !result.Success)
            {
                var detail = string.IsNullOrWhiteSpace(result.Output)
                    ? ("exit " + result.ExitCode)
                    : RedactSecrets(result.Output.Trim());
                throw new InvalidOperationException("git " + logArgs + " fallito: " + detail);
            }
            return result;
        }

        private string GetGitPersonalAccessToken()
        {
            if (_gitAuthContext != null && !string.IsNullOrWhiteSpace(_gitAuthContext.ConnectionId))
            {
                var store = GitConnectionStore.Instance;
                if (store != null)
                {
                    var fromConn = store.ResolvePersonalAccessToken(_gitAuthContext.ConnectionId);
                    if (!string.IsNullOrWhiteSpace(fromConn)) return fromConn;
                }
            }
            var prefs = PreferencesStore.Instance != null ? PreferencesStore.Instance.Current : null;
            return prefs != null ? (prefs.GitPersonalAccessToken ?? "").Trim() : "";
        }

        /// <summary>
        /// Per push/fetch/pull HTTPS: header Authorization Basic (x-access-token:PAT)
        /// al posto del prompt credenziali. Il remote in .git resta senza token.
        /// </summary>
        private string ApplyGitTokenAuth(string args, out string logArgs)
        {
            logArgs = args ?? "";
            var token = GetGitPersonalAccessToken();
            if (string.IsNullOrWhiteSpace(token) || !IsNetworkGitCommand(args))
                return args ?? "";
            var basic = Convert.ToBase64String(Encoding.ASCII.GetBytes("x-access-token:" + token));
            var header = "AUTHORIZATION: basic " + basic;
            var withAuth = "-c http.extraHeader=" + Quote(header) + " " + (args ?? "");
            logArgs = "-c http.extraHeader=" + Quote("AUTHORIZATION: basic ***") + " " + (args ?? "");
            return withAuth;
        }

        private static bool IsNetworkGitCommand(string args)
        {
            var a = (args ?? "").TrimStart();
            if (a.Length == 0) return false;
            return a.StartsWith("push", StringComparison.OrdinalIgnoreCase)
                || a.StartsWith("fetch", StringComparison.OrdinalIgnoreCase)
                || a.StartsWith("pull", StringComparison.OrdinalIgnoreCase)
                || a.StartsWith("ls-remote", StringComparison.OrdinalIgnoreCase)
                || a.StartsWith("clone", StringComparison.OrdinalIgnoreCase);
        }

        private string RedactSecrets(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var token = GetGitPersonalAccessToken();
            var result = text;
            if (!string.IsNullOrWhiteSpace(token) && result.IndexOf(token, StringComparison.Ordinal) >= 0)
                result = result.Replace(token, "***");
            // Maschera anche Basic lunghi nel log
            const string marker = "AUTHORIZATION: basic ";
            var idx = result.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            while (idx >= 0)
            {
                var start = idx + marker.Length;
                var end = start;
                while (end < result.Length && !char.IsWhiteSpace(result[end]) && result[end] != '"' && result[end] != '\'')
                    end++;
                if (end > start)
                    result = result.Substring(0, start) + "***" + result.Substring(end);
                idx = result.IndexOf(marker, start + 3, StringComparison.OrdinalIgnoreCase);
            }
            return result;
        }
    }
}
