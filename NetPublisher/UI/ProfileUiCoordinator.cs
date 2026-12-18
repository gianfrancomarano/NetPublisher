using System;
using System.Windows;
using System.Windows.Controls;
using NetPublisher.Models;
using NetPublisher.Themes;

namespace NetPublisher.UI
{
    public sealed class ProfileFormRefs
    {
        public TextBox TxtSolutionPath { get; set; }
        public ComboBox CmbSolutions { get; set; }
        public TextBox TxtPublishPath { get; set; }
        public TextBox TxtGitRepo { get; set; }
        public TextBox TxtGitRemoteUrl { get; set; }
        public TextBox TxtGitRemote { get; set; }
        public TextBox TxtGitBranch { get; set; }
        public CheckBox ChkGitSources { get; set; }
        public CheckBox ChkGitRelease { get; set; }
        public CheckBox ChkGitCommit { get; set; }
        public CheckBox ChkGitPush { get; set; }
        public CheckBox ChkGitTag { get; set; }
        public TextBox TxtGitCommitMsg { get; set; }
        public TextBox TxtGitTagPrefix { get; set; }
        public ComboBox CmbGitConnection { get; set; }
        public TextBlock LblGitStatus { get; set; }
        public CheckBox ChkShowTabCompleto { get; set; }
        public CheckBox ChkShowTabCompresso { get; set; }
        public CheckBox ChkShowTabGit { get; set; }
        public CheckBox ChkShowTabCopia { get; set; }
    }

    public sealed class ProfileBindHooks
    {
        public Action RefreshPublishProjectCombo { get; set; }
        public Action RefreshPublishProfileCombo { get; set; }
        public Action RefreshPublishPathFromSolution { get; set; }
        public Action RefreshReadmeLinks { get; set; }
        public Action RefreshFtpExplorerConnectState { get; set; }
        public Action RefreshGitConnections { get; set; }
        public Func<System.Threading.Tasks.Task> RefreshGitStatusUiAsync { get; set; }
        public Func<string> GetProfileJsonPath { get; set; }
        public Action ApplyTabVisibility { get; set; }
        public Action LoadCopyGrid { get; set; }
    }

    public sealed class ProfileUiCoordinator
    {
        private int _loadingUiDepth;
        private Border _badgePanel;
        private TextBlock _badgeLabel;

        public SolutionProfile Current { get; set; }
        public bool ProfileUiReady { get; set; }
        public bool IsProfileDirty { get; private set; }
        public bool IsLoadingUi => _loadingUiDepth > 0;
        public bool CanNotifyProfileDirty => ProfileUiReady && !IsLoadingUi && Current != null;

        public void ConfigureSaveBadge(Border panel, TextBlock label)
        {
            _badgePanel = panel;
            _badgeLabel = label;
        }

        public void BeginLoadingUi()
        {
            _loadingUiDepth++;
        }

        public void EndLoadingUi()
        {
            if (_loadingUiDepth > 0) _loadingUiDepth--;
        }

        public void NotifyUserProfileDirty()
        {
            if (!CanNotifyProfileDirty) return;
            SetProfileSaveBadgeModified();
        }

        public void SetProfileSaveBadgeModified()
        {
            IsProfileDirty = true;
            if (_badgePanel == null || _badgeLabel == null) return;
            _badgeLabel.Text = "MODIFICATO";
            _badgeLabel.Foreground = AppTheme.LogLineTextOnErrorBrush;
            _badgePanel.Background = AppTheme.ProfileModifiedBackgroundBrush;
            _badgePanel.Visibility = Visibility.Visible;
        }

        public void SetProfileSaveBadgeSaved()
        {
            IsProfileDirty = false;
            if (_badgePanel == null || _badgeLabel == null) return;
            _badgeLabel.Text = "SALVATO";
            _badgeLabel.Foreground = AppTheme.LogLineTextOnErrorBrush;
            _badgePanel.Background = AppTheme.ProfileSavedBackgroundBrush;
            _badgePanel.Visibility = Visibility.Visible;
        }

        public void HideProfileSaveBadge()
        {
            IsProfileDirty = false;
            if (_badgePanel == null) return;
            _badgePanel.Visibility = Visibility.Collapsed;
        }

        public void BindProfileToUi(ProfileFormRefs f, FtpTabPair ftp, ProfileBindHooks hooks)
        {
            if (Current == null || f == null) return;
            BeginLoadingUi();
            try
            {
                if (f.TxtSolutionPath != null)
                    f.TxtSolutionPath.Text = Current.SolutionPath ?? "";
                hooks?.RefreshPublishProjectCombo?.Invoke();
                hooks?.RefreshPublishProfileCombo?.Invoke();
                var profileJsonPath = hooks?.GetProfileJsonPath?.Invoke() ?? "";
                if (f.CmbSolutions != null)
                    f.CmbSolutions.ToolTip = string.IsNullOrWhiteSpace(profileJsonPath)
                        ? null
                        : "Profilo DB: " + profileJsonPath;
                hooks?.RefreshPublishPathFromSolution?.Invoke();
                if (Current.Ftp == null) Current.Ftp = new FtpConfig { TransferMode = FtpTransferMode.Full };
                if (Current.FtpZip == null) Current.FtpZip = new FtpConfig { TransferMode = FtpTransferMode.Zip };
                ftp?.LoadFrom(Current);
                if (Current.Git == null) Current.Git = new GitConfig();
                // Repository = Path soluzione (sempre allineato; niente residui di altri profili).
                Current.Git.RepositoryPath = Services.GitPublishService.SuggestRepositoryPath(Current.SolutionPath);
                if (f.TxtGitRepo != null) f.TxtGitRepo.Text = Current.Git.RepositoryPath ?? "";
                // Dopo aver impostato il repo: così i link README vedono i file giusti.
                hooks?.RefreshReadmeLinks?.Invoke();
                if (f.TxtGitRemoteUrl != null) f.TxtGitRemoteUrl.Text = Current.Git.RemoteUrl ?? "";
                if (f.TxtGitRemote != null)
                    f.TxtGitRemote.Text = string.IsNullOrWhiteSpace(Current.Git.RemoteName) ? "origin" : Current.Git.RemoteName;
                if (f.TxtGitBranch != null)
                    f.TxtGitBranch.Text = string.IsNullOrWhiteSpace(Current.Git.Branch) ? "main" : Current.Git.Branch;
                if (f.ChkGitSources != null) f.ChkGitSources.IsChecked = Current.Git.WantsSources();
                if (f.ChkGitRelease != null) f.ChkGitRelease.IsChecked = Current.Git.WantsRelease();
                if (f.ChkGitCommit != null) f.ChkGitCommit.IsChecked = Current.Git.AutoCommit;
                if (f.ChkGitPush != null) f.ChkGitPush.IsChecked = Current.Git.AutoPush;
                if (f.ChkGitTag != null) f.ChkGitTag.IsChecked = Current.Git.TagVersion;
                if (f.TxtGitCommitMsg != null)
                    f.TxtGitCommitMsg.Text = string.IsNullOrWhiteSpace(Current.Git.CommitMessageTemplate)
                        ? "Deploy v{version} - {date}"
                        : Current.Git.CommitMessageTemplate;
                if (f.TxtGitTagPrefix != null)
                    f.TxtGitTagPrefix.Text = string.IsNullOrWhiteSpace(Current.Git.TagPrefix) ? "v" : Current.Git.TagPrefix;
                if (f.LblGitStatus != null) f.LblGitStatus.Text = "—";
                hooks?.RefreshGitConnections?.Invoke();
                SelectGitConnectionInCombo(f.CmbGitConnection, Current.Git.ConnectionId);
                SolutionProfile.NormalizeTabVisibility(Current);
                if (f.ChkShowTabCompleto != null) f.ChkShowTabCompleto.IsChecked = Current.IsShowTabCompleto();
                if (f.ChkShowTabCompresso != null) f.ChkShowTabCompresso.IsChecked = Current.IsShowTabCompresso();
                if (f.ChkShowTabGit != null) f.ChkShowTabGit.IsChecked = Current.IsShowTabGit();
                if (f.ChkShowTabCopia != null) f.ChkShowTabCopia.IsChecked = Current.IsShowTabCopia();
                hooks?.LoadCopyGrid?.Invoke();
                hooks?.ApplyTabVisibility?.Invoke();
                hooks?.RefreshFtpExplorerConnectState?.Invoke();
                var gitTask = hooks?.RefreshGitStatusUiAsync?.Invoke();
                if (gitTask != null)
                    _ = gitTask;
            }
            finally
            {
                EndLoadingUi();
            }
        }

        private static void SelectGitConnectionInCombo(ComboBox cmb, string connectionId)
        {
            if (cmb == null) return;
            if (string.IsNullOrWhiteSpace(connectionId))
            {
                if (cmb.Items.Count > 0) cmb.SelectedIndex = 0;
                return;
            }
            for (var i = 0; i < cmb.Items.Count; i++)
            {
                var item = cmb.Items[i] as ConnectionListItem;
                if (item != null && string.Equals(item.Id, connectionId, StringComparison.OrdinalIgnoreCase))
                {
                    cmb.SelectedIndex = i;
                    return;
                }
            }
            if (cmb.Items.Count > 0) cmb.SelectedIndex = 0;
        }

        public void ApplyUiToProfile(ProfileFormRefs f, FtpTabPair ftp)
        {
            if (Current == null || f == null) return;
            if (Current.Ftp == null) Current.Ftp = new FtpConfig { TransferMode = FtpTransferMode.Full };
            if (Current.FtpZip == null) Current.FtpZip = new FtpConfig { TransferMode = FtpTransferMode.Zip };
            if (f.TxtPublishPath != null && !f.TxtPublishPath.IsReadOnly)
            {
                var typed = (f.TxtPublishPath.Text ?? "").Trim().Replace("\u200B", "");
                Current.PublishDirectoryOverride = typed.StartsWith("(", StringComparison.Ordinal) ? "" : typed;
            }
            ftp?.SaveTo(Current);
            Current.Ftp.TransferMode = FtpTransferMode.Full;
            Current.FtpZip.TransferMode = FtpTransferMode.Zip;
            if (Current.Git == null) Current.Git = new GitConfig();
            if (f.CmbGitConnection != null)
            {
                var item = f.CmbGitConnection.SelectedItem as ConnectionListItem;
                Current.Git.ConnectionId = item != null ? (item.Id ?? "") : "";
            }
            Current.Git.RepositoryPath = Services.GitPublishService.SuggestRepositoryPath(Current.SolutionPath);
            if (f.TxtGitRepo != null) f.TxtGitRepo.Text = Current.Git.RepositoryPath ?? "";
            if (f.TxtGitRemoteUrl != null) Current.Git.RemoteUrl = f.TxtGitRemoteUrl.Text.Trim();
            if (f.TxtGitRemote != null)
                Current.Git.RemoteName = string.IsNullOrWhiteSpace(f.TxtGitRemote.Text) ? "origin" : f.TxtGitRemote.Text.Trim();
            if (f.TxtGitBranch != null)
                Current.Git.Branch = string.IsNullOrWhiteSpace(f.TxtGitBranch.Text) ? "main" : f.TxtGitBranch.Text.Trim();
            if (f.ChkGitSources != null) Current.Git.DistributeSources = f.ChkGitSources.IsChecked == true;
            if (f.ChkGitRelease != null) Current.Git.DistributeRelease = f.ChkGitRelease.IsChecked == true;
            if (f.ChkGitCommit != null) Current.Git.AutoCommit = f.ChkGitCommit.IsChecked == true;
            if (f.ChkGitPush != null) Current.Git.AutoPush = f.ChkGitPush.IsChecked == true;
            if (f.ChkGitTag != null) Current.Git.TagVersion = f.ChkGitTag.IsChecked == true;
            if (f.TxtGitCommitMsg != null) Current.Git.CommitMessageTemplate = f.TxtGitCommitMsg.Text.Trim();
            if (string.IsNullOrWhiteSpace(Current.Git.CommitMessageTemplate))
                Current.Git.CommitMessageTemplate = "Deploy v{version} - {date}";
            if (f.TxtGitTagPrefix != null)
                Current.Git.TagPrefix = string.IsNullOrWhiteSpace(f.TxtGitTagPrefix.Text)
                    ? "v"
                    : f.TxtGitTagPrefix.Text.Trim();
            if (f.ChkShowTabCompleto != null) Current.ShowTabCompleto = f.ChkShowTabCompleto.IsChecked == true;
            if (f.ChkShowTabCompresso != null) Current.ShowTabCompresso = f.ChkShowTabCompresso.IsChecked == true;
            if (f.ChkShowTabGit != null) Current.ShowTabGit = f.ChkShowTabGit.IsChecked == true;
            if (f.ChkShowTabCopia != null) Current.ShowTabCopia = f.ChkShowTabCopia.IsChecked == true;
            Current.Ftp.Enabled = Current.IsShowTabCompleto();
            Current.FtpZip.Enabled = Current.IsShowTabCompresso();
            Current.Git.Enabled = Current.IsShowTabGit();
            PublishDirection.EnsureUploadOnly(Current);
        }
    }
}
