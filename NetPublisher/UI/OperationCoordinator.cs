using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using NetPublisher.Models;

namespace NetPublisher.UI
{
    public sealed class OperationUiTargets
    {
        public Button BtnRunWorkflow { get; set; }
        public Button BtnPublishProject { get; set; }
        public Button BtnManageReadme { get; set; }
        public FtpTabPair FtpTabs { get; set; }
        public Button BtnGitDistribute { get; set; }
        public Button BtnDistributeCopy { get; set; }
        public Button BtnFtpOrphans { get; set; }
        public Button BtnFtpZipOrphans { get; set; }
        public Button BtnGitOrphans { get; set; }
        public Button BtnGitInit { get; set; }
        public Button BtnGitRemove { get; set; }
        public Button BtnGitRemote { get; set; }
        public Button BtnGitUpdate { get; set; }
        public Button BtnGitStatus { get; set; }
        public Button BtnDeleteProfile { get; set; }
        public System.Windows.Controls.MenuItem MnuDeleteProfile { get; set; }
        public Button BtnPublishToSite { get; set; }
        public Button BtnClearSnapshot { get; set; }
        public Button BtnSave { get; set; }
        public Button BtnSaveAs { get; set; }
        public Button BtnOpenInVisualStudio { get; set; }
    }

    public sealed class OperationCoordinator
    {
        private bool _workflowRunning;

        public bool WorkflowRunning => _workflowRunning;

        public async Task RunOperationAsync(
            Window owner,
            SolutionProfile current,
            string name,
            Action applyUiToProfile,
            Action rememberLastProfile,
            Action<string> setStatusReady,
            Action<string> setStatusError,
            Action<string> log,
            Action<string> logError,
            ProcessProgress progress,
            OperationUiTargets targets,
            Func<SolutionProfile, Action<string>, CancellationToken, Task> action)
        {
            if (_workflowRunning) return;
            if (current == null)
            {
                MessageBox.Show(owner, "Seleziona una soluzione prima di eseguire " + name + ".", name, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            applyUiToProfile?.Invoke();
            _workflowRunning = true;
            SetOperationButtonsEnabled(targets, false);
            try
            {
                await action(current, log, CancellationToken.None);
                rememberLastProfile?.Invoke();
                setStatusReady?.Invoke(name + " ok");
            }
            catch (Exception ex)
            {
                var message = FormatExceptionMessage(ex);
                if (progress != null && progress.IsBusy)
                    progress.EndFailure(message);
                logError?.Invoke(name + " interrotto: " + message);
                setStatusError?.Invoke(name + " errore");
                MessageBox.Show(owner, message, name, MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            finally
            {
                _workflowRunning = false;
                SetOperationButtonsEnabled(targets, true);
            }
        }

        /// <summary>Scarta TargetInvocationException / AggregateException e espone il messaggio utile.</summary>
        public static string FormatExceptionMessage(Exception ex)
        {
            var cur = ex;
            while (cur is System.Reflection.TargetInvocationException && cur.InnerException != null)
                cur = cur.InnerException;
            while (cur is AggregateException agg && agg.InnerExceptions != null && agg.InnerExceptions.Count > 0)
                cur = agg.InnerExceptions[0];
            return cur != null && !string.IsNullOrWhiteSpace(cur.Message)
                ? cur.Message
                : (ex != null ? ex.Message : "Errore sconosciuto.");
        }

        /// <summary>Abilita o disabilita i pulsanti delle operazioni lunghe.</summary>
        public void SetOperationButtonsEnabled(OperationUiTargets t, bool enabled)
        {
            if (t == null) return;
            if (t.BtnRunWorkflow != null) t.BtnRunWorkflow.IsEnabled = enabled;
            if (t.BtnPublishProject != null) t.BtnPublishProject.IsEnabled = enabled;
            if (t.BtnManageReadme != null) t.BtnManageReadme.IsEnabled = enabled;
            t.FtpTabs?.SetTransfersEnabled(enabled);
            if (t.BtnGitDistribute != null) t.BtnGitDistribute.IsEnabled = enabled;
            if (t.BtnDistributeCopy != null) t.BtnDistributeCopy.IsEnabled = enabled;
            if (t.BtnFtpOrphans != null) t.BtnFtpOrphans.IsEnabled = enabled;
            if (t.BtnFtpZipOrphans != null) t.BtnFtpZipOrphans.IsEnabled = enabled;
            if (t.BtnGitOrphans != null) t.BtnGitOrphans.IsEnabled = enabled;
            if (t.BtnGitInit != null) t.BtnGitInit.IsEnabled = enabled;
            if (t.BtnGitRemove != null) t.BtnGitRemove.IsEnabled = enabled;
            if (t.BtnGitRemote != null) t.BtnGitRemote.IsEnabled = enabled;
            if (t.BtnGitUpdate != null) t.BtnGitUpdate.IsEnabled = enabled;
            if (t.BtnGitStatus != null) t.BtnGitStatus.IsEnabled = enabled;
            if (t.BtnDeleteProfile != null) t.BtnDeleteProfile.IsEnabled = enabled;
            if (t.MnuDeleteProfile != null) t.MnuDeleteProfile.IsEnabled = enabled;
            if (t.BtnPublishToSite != null) t.BtnPublishToSite.IsEnabled = enabled;
            if (t.BtnClearSnapshot != null) t.BtnClearSnapshot.IsEnabled = enabled;
            if (t.BtnSave != null) t.BtnSave.IsEnabled = enabled;
            if (t.BtnSaveAs != null) t.BtnSaveAs.IsEnabled = enabled;
            if (t.BtnOpenInVisualStudio != null) t.BtnOpenInVisualStudio.IsEnabled = enabled;
        }
    }
}
