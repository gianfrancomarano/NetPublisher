using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NetPublisher.Models;

namespace NetPublisher.Services
{
    public sealed class GitRepoRecoveryPlan
    {
        public bool RequiresAction { get; set; }
        public IList<string> Problems { get; } = new List<string>();
        public IList<string> Actions { get; } = new List<string>();
        public GitRecoveryStrategy Strategy { get; set; } = GitRecoveryStrategy.None;
        public IList<string> UnmergedPaths { get; } = new List<string>();
    }

    [Flags]
    public enum GitRecoveryStrategy
    {
        None = 0,
        CompleteRebaseKeepLocalReadmes = 1,
        CompleteMergeKeepLocalReadmes = 2,
        AbortRebase = 4,
        AbortMerge = 8,
        SyncRemoteFromProfile = 16
    }

    /// <summary>Rileva repository Git bloccati e applica correzioni dopo conferma utente.</summary>
    public static class GitRepoAutoRecovery
    {
        private const string GitEditorEnv = "true";

        public static async Task<GitRepoRecoveryPlan> AnalyzeAsync(
            string gitExe,
            string repoPath,
            GitConfig git,
            Action<string> log,
            CancellationToken ct)
        {
            var plan = new GitRepoRecoveryPlan();
            if (string.IsNullOrWhiteSpace(repoPath) || !GitPublishService.IsGitRepository(repoPath))
                return plan;
            repoPath = Path.GetFullPath(repoPath);
            var rebase = IsRebaseInProgress(repoPath);
            var merge = IsMergeInProgress(repoPath);
            var unmerged = await ListUnmergedAsync(gitExe, repoPath, log, ct).ConfigureAwait(false);
            foreach (var p in unmerged)
                plan.UnmergedPaths.Add(p);
            if (rebase)
                plan.Problems.Add("Rebase Git in corso (operazione interrotta).");
            if (merge)
                plan.Problems.Add("Merge Git in corso (operazione interrotta).");
            if (unmerged.Count > 0)
                plan.Problems.Add("File in conflitto: " + string.Join(", ", unmerged));
            var remoteName = string.IsNullOrWhiteSpace(git?.RemoteName) ? "origin" : git.RemoteName.Trim();
            var profileUrl = (git?.RemoteUrl ?? "").Trim();
            if (!string.IsNullOrWhiteSpace(profileUrl))
            {
                var currentUrl = await GetRemoteUrlAsync(gitExe, repoPath, remoteName, log, ct).ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(currentUrl)
                    && !UrlsEqual(currentUrl, profileUrl))
                {
                    plan.Problems.Add("Remote «" + remoteName + "» (" + currentUrl + ") diverso dall'URL del profilo.");
                    plan.Actions.Add("Impostare remote «" + remoteName + "» su: " + profileUrl);
                    plan.Strategy = CombineStrategy(plan.Strategy, GitRecoveryStrategy.SyncRemoteFromProfile);
                }
            }
            var readmeOnly = unmerged.Count > 0 && unmerged.All(IsReadmeFile);
            if (rebase && readmeOnly)
            {
                plan.Actions.Add("Risolvere i conflitti sui README mantenendo la versione del tuo commit locale.");
                plan.Actions.Add("Completare il rebase (git rebase --continue).");
                plan.Strategy = CombineStrategy(plan.Strategy, GitRecoveryStrategy.CompleteRebaseKeepLocalReadmes);
            }
            else if (merge && readmeOnly)
            {
                plan.Actions.Add("Risolvere i conflitti sui README mantenendo la versione del branch corrente.");
                plan.Actions.Add("Completare il merge.");
                plan.Strategy = CombineStrategy(plan.Strategy, GitRecoveryStrategy.CompleteMergeKeepLocalReadmes);
            }
            else if (rebase)
            {
                plan.Actions.Add("Annullare il rebase (git rebase --abort) per sbloccare il repository.");
                plan.Strategy = CombineStrategy(plan.Strategy, GitRecoveryStrategy.AbortRebase);
            }
            else if (merge)
            {
                plan.Actions.Add("Annullare il merge (git merge --abort) per sbloccare il repository.");
                plan.Strategy = CombineStrategy(plan.Strategy, GitRecoveryStrategy.AbortMerge);
            }
            else if (unmerged.Count > 0)
            {
                plan.Problems.Add("Indice Git con file non risolti (impossibile cambiare branch).");
                plan.Actions.Add("Annullare rebase/merge se presente, altrimenti ripristinare i README e segnare risolti.");
                if (readmeOnly)
                {
                    plan.Strategy = CombineStrategy(plan.Strategy, GitRecoveryStrategy.CompleteRebaseKeepLocalReadmes);
                    plan.Actions.Clear();
                    plan.Actions.Add("Segnare i README come risolti (versione in cartella).");
                }
                else
                {
                    plan.Strategy = CombineStrategy(plan.Strategy, GitRecoveryStrategy.AbortRebase);
                }
            }
            plan.RequiresAction = plan.Problems.Count > 0 && plan.Strategy != GitRecoveryStrategy.None;
            if (plan.RequiresAction && plan.Actions.Count == 0)
                plan.Actions.Add("Applicare le correzioni elencate sopra.");
            return plan;
        }

        public static bool Confirm(GitRepoRecoveryPlan plan, string repoPath)
        {
            if (plan == null || !plan.RequiresAction) return true;
            var sb = new StringBuilder();
            sb.AppendLine("NetPublisher ha rilevato problemi nel repository:");
            sb.AppendLine();
            foreach (var p in plan.Problems)
                sb.AppendLine("• " + p);
            sb.AppendLine();
            sb.AppendLine("Correzioni automatiche proposte:");
            var n = 1;
            foreach (var a in plan.Actions)
            {
                sb.AppendLine(n + ". " + a);
                n++;
            }
            sb.AppendLine();
            sb.AppendLine("Cartella:");
            sb.AppendLine(repoPath ?? "");
            sb.AppendLine();
            sb.AppendLine("Procedere con la correzione automatica?");
            return ShowConfirmDialog(sb.ToString());
        }

        public static async Task ExecuteAsync(
            string gitExe,
            string repoPath,
            GitConfig git,
            GitRepoRecoveryPlan plan,
            Action<string> log,
            CancellationToken ct)
        {
            if (plan == null || !plan.RequiresAction) return;
            repoPath = Path.GetFullPath(repoPath);
            var remoteName = string.IsNullOrWhiteSpace(git?.RemoteName) ? "origin" : git.RemoteName.Trim();
            if (HasStrategy(plan, GitRecoveryStrategy.SyncRemoteFromProfile)
                && !string.IsNullOrWhiteSpace(git?.RemoteUrl))
            {
                log?.Invoke("Git (NP): allineamento remote dal profilo…");
                await RunGitEnvAsync(gitExe, repoPath, "remote set-url " + Quote(remoteName) + " " + Quote(git.RemoteUrl.Trim()), log, ct)
                    .ConfigureAwait(false);
            }
            if (HasStrategy(plan, GitRecoveryStrategy.AbortRebase) && IsRebaseInProgress(repoPath))
            {
                log?.Invoke("Git (NP): annullamento rebase…");
                await RunGitEnvAsync(gitExe, repoPath, "rebase --abort", log, ct).ConfigureAwait(false);
            }
            if (HasStrategy(plan, GitRecoveryStrategy.AbortMerge) && IsMergeInProgress(repoPath))
            {
                log?.Invoke("Git (NP): annullamento merge…");
                await RunGitEnvAsync(gitExe, repoPath, "merge --abort", log, ct).ConfigureAwait(false);
            }
            if (HasStrategy(plan, GitRecoveryStrategy.CompleteRebaseKeepLocalReadmes))
                await CompleteRebaseReadmesAsync(gitExe, repoPath, plan, log, ct).ConfigureAwait(false);
            if (HasStrategy(plan, GitRecoveryStrategy.CompleteMergeKeepLocalReadmes))
                await CompleteMergeReadmesAsync(gitExe, repoPath, plan, log, ct).ConfigureAwait(false);
        }

        /// <summary>Analizza, chiede conferma se serve, esegue. Ritorna true se ha applicato correzioni.</summary>
        public static async Task<bool> TryRecoverAsync(
            string gitExe,
            string repoPath,
            GitConfig git,
            Action<string> log,
            CancellationToken ct)
        {
            var plan = await AnalyzeAsync(gitExe, repoPath, git, log, ct).ConfigureAwait(false);
            if (!plan.RequiresAction) return false;
            if (!Confirm(plan, repoPath))
                throw new OperationCanceledException("Operazione Git annullata: correzione automatica non confermata.");
            log?.Invoke("Git (NP): correzione automatica confermata dall'operatore.");
            await ExecuteAsync(gitExe, repoPath, git, plan, log, ct).ConfigureAwait(false);
            log?.Invoke("Git (NP): correzione automatica completata.");
            return true;
        }

        public static bool LooksLikeBlockedIndexError(string gitOutput)
        {
            if (string.IsNullOrWhiteSpace(gitOutput)) return false;
            var t = gitOutput;
            return t.IndexOf("resolve your current index first", StringComparison.OrdinalIgnoreCase) >= 0
                || t.IndexOf("needs merge", StringComparison.OrdinalIgnoreCase) >= 0
                || t.IndexOf("fix conflicts", StringComparison.OrdinalIgnoreCase) >= 0
                || t.IndexOf("rebase in progress", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static async Task CompleteRebaseReadmesAsync(
            string gitExe, string repoPath, GitRepoRecoveryPlan plan, Action<string> log, CancellationToken ct)
        {
            var files = ResolveReadmeTargets(plan);
            if (files.Count == 0) return;
            for (var attempt = 0; attempt < 5 && IsRebaseInProgress(repoPath); attempt++)
            {
                ct.ThrowIfCancellationRequested();
                var args = "checkout --theirs -- " + string.Join(" ", files.Select(Quote));
                log?.Invoke("Git (NP): " + args);
                await RunGitEnvAsync(gitExe, repoPath, args, log, ct).ConfigureAwait(false);
                await RunGitEnvAsync(gitExe, repoPath, "add " + string.Join(" ", files.Select(Quote)), log, ct)
                    .ConfigureAwait(false);
                log?.Invoke("Git (NP): rebase --continue");
                await RunGitEnvAsync(gitExe, repoPath, "-c core.editor=true rebase --continue", log, ct)
                    .ConfigureAwait(false);
            }
            if (IsRebaseInProgress(repoPath))
                throw new InvalidOperationException("Rebase non completato dopo la correzione automatica sui README.");
        }

        private static async Task CompleteMergeReadmesAsync(
            string gitExe, string repoPath, GitRepoRecoveryPlan plan, Action<string> log, CancellationToken ct)
        {
            var files = ResolveReadmeTargets(plan);
            if (files.Count == 0) return;
            var args = "checkout --ours -- " + string.Join(" ", files.Select(Quote));
            log?.Invoke("Git (NP): " + args);
            await RunGitEnvAsync(gitExe, repoPath, args, log, ct).ConfigureAwait(false);
            await RunGitEnvAsync(gitExe, repoPath, "add " + string.Join(" ", files.Select(Quote)), log, ct)
                .ConfigureAwait(false);
            log?.Invoke("Git (NP): commit merge (README risolti)");
            await RunGitEnvAsync(gitExe, repoPath, "-c core.editor=true commit --no-edit", log, ct).ConfigureAwait(false);
        }

        private static IList<string> ResolveReadmeTargets(GitRepoRecoveryPlan plan)
        {
            var list = new List<string>();
            if (plan.UnmergedPaths.Count > 0)
            {
                foreach (var p in plan.UnmergedPaths)
                    if (IsReadmeFile(p)) list.Add(p);
            }
            if (list.Count == 0)
            {
                list.Add(ReadmeAiService.FileNameEn);
                list.Add(ReadmeAiService.FileNameIt);
            }
            return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        private static async Task<IList<string>> ListUnmergedAsync(
            string gitExe, string repoPath, Action<string> log, CancellationToken ct)
        {
            var result = await TryRunGitQuietAsync(gitExe, repoPath, "ls-files -u", log, ct).ConfigureAwait(false);
            if (!result.Success || string.IsNullOrWhiteSpace(result.Output)) return new List<string>();
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in result.Output.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 4) paths.Add(parts[3]);
            }
            return paths.ToList();
        }

        private static async Task<string> GetRemoteUrlAsync(
            string gitExe, string repoPath, string remoteName, Action<string> log, CancellationToken ct)
        {
            var result = await TryRunGitQuietAsync(
                gitExe, repoPath, "remote get-url " + Quote(remoteName), log, ct).ConfigureAwait(false);
            return result.Success ? (result.Output ?? "").Trim() : "";
        }

        private static Task<ProcessResult> TryRunGitQuietAsync(
            string gitExe, string repoPath, string args, Action<string> log, CancellationToken ct)
        {
            return ProcessRunner.RunAsync(gitExe, args, repoPath, line =>
            {
                if (!string.IsNullOrWhiteSpace(line)) log?.Invoke(line);
            }, GitEnv(), ct);
        }

        private static async Task RunGitEnvAsync(
            string gitExe, string repoPath, string args, Action<string> log, CancellationToken ct)
        {
            log?.Invoke("git " + args);
            var result = await ProcessRunner.RunAsync(gitExe, args, repoPath, line =>
            {
                if (!string.IsNullOrWhiteSpace(line)) log?.Invoke(line);
            }, GitEnv(), ct).ConfigureAwait(false);
            if (!result.Success)
            {
                var detail = string.IsNullOrWhiteSpace(result.Output)
                    ? ("exit " + result.ExitCode)
                    : result.Output.Trim();
                throw new InvalidOperationException("git " + args + " fallito: " + detail);
            }
        }

        private static Dictionary<string, string> GitEnv()
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["GIT_TERMINAL_PROMPT"] = "0",
                ["GIT_EDITOR"] = GitEditorEnv
            };
        }

        private static bool IsRebaseInProgress(string repoPath)
        {
            var git = Path.Combine(repoPath, ".git");
            return Directory.Exists(Path.Combine(git, "rebase-merge"))
                || Directory.Exists(Path.Combine(git, "rebase-apply"));
        }

        private static bool IsMergeInProgress(string repoPath)
        {
            return File.Exists(Path.Combine(repoPath, ".git", "MERGE_HEAD"));
        }

        private static bool IsReadmeFile(string path)
        {
            var name = Path.GetFileName(path ?? "");
            return string.Equals(name, ReadmeAiService.FileNameEn, StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, ReadmeAiService.FileNameIt, StringComparison.OrdinalIgnoreCase);
        }

        private static bool UrlsEqual(string a, string b)
        {
            return string.Equals(NormalizeUrl(a), NormalizeUrl(b), StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return "";
            var u = url.Trim().TrimEnd('/');
            if (u.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
                u = u.Substring(0, u.Length - 4);
            return u;
        }

        private static GitRecoveryStrategy CombineStrategy(GitRecoveryStrategy current, GitRecoveryStrategy add)
        {
            if (current == GitRecoveryStrategy.None) return add;
            if (add == GitRecoveryStrategy.None) return current;
            return current | add;
        }

        private static bool HasStrategy(GitRepoRecoveryPlan plan, GitRecoveryStrategy flag)
        {
            return (plan.Strategy & flag) == flag;
        }

        private static string Quote(string value)
        {
            if (value == null) return "\"\"";
            if (value.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return value;
            return "\"" + value.Replace("\"", "\\\"") + "\"";
        }

        private static bool ShowConfirmDialog(string message)
        {
            var ok = false;
            void Show()
            {
                var dlg = new System.Windows.Window
                {
                    Title = "Correzione automatica Git",
                    Width = 560,
                    Height = 420,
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
                var scroll = new System.Windows.Controls.ScrollViewer
                {
                    VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto,
                    Content = new System.Windows.Controls.TextBlock
                    {
                        Text = message,
                        TextWrapping = System.Windows.TextWrapping.Wrap
                    }
                };
                var btnOk = new System.Windows.Controls.Button
                {
                    Content = "Sì, correggi e continua",
                    MinWidth = 160,
                    Height = 32,
                    Margin = new System.Windows.Thickness(0, 0, 8, 0),
                    IsDefault = true
                };
                var btnCancel = new System.Windows.Controls.Button
                {
                    Content = "Annulla",
                    MinWidth = 100,
                    Height = 32,
                    IsCancel = true
                };
                btnOk.Click += (_, __) => { ok = true; dlg.DialogResult = true; dlg.Close(); };
                btnCancel.Click += (_, __) => { dlg.DialogResult = false; dlg.Close(); };
                buttons.Children.Add(btnOk);
                buttons.Children.Add(btnCancel);
                root.Children.Add(buttons);
                root.Children.Add(scroll);
                dlg.Content = root;
                dlg.ShowDialog();
            }
            var app = System.Windows.Application.Current;
            if (app != null && !app.Dispatcher.CheckAccess())
                app.Dispatcher.Invoke(Show);
            else
                Show();
            return ok;
        }
    }
}
