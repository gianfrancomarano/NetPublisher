using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Windows.Threading;
using CustomWPFControls.Controls;

namespace NetPublisher.UI
{
    /// <summary>Aggiorna la barra di stato delle operazioni e registra i risultati nel log.</summary>
    public sealed class ProcessProgress
    {
        private readonly OperationStatusBar _statusBar;
        private readonly Action<string> _setIdleStatus;
        /// <summary>message, isError</summary>
        private readonly Action<string, bool> _log;
        private readonly Dispatcher _dispatcher;
        private string _transferOperation;
        private int _transferTotal;
        private int _transferCurrent;
        private int _globalStart;
        private int _globalEnd;
        private bool _inTransfer;
        private readonly Stopwatch _uiThrottle = Stopwatch.StartNew();
        private const int UiThrottleMs = 120;

        /// <summary>Collega gli aggiornamenti alla barra visibile e al dispatcher della finestra.</summary>
        public ProcessProgress(
            OperationStatusBar statusBar,
            Action<string> setIdleStatus,
            Action<string, bool> log)
        {
            _statusBar = statusBar;
            _setIdleStatus = setIdleStatus;
            _log = log;
            _dispatcher = statusBar.Dispatcher;
        }

        public bool IsBusy { get; private set; }

        /// <summary>Inizia l’operazione da zero, mostra la fase e avvia il cronometro.</summary>
        public void Begin(string processName)
        {
            IsBusy = true;
            _inTransfer = false;
            SafeUi(() =>
            {
                _statusBar.BeginProgress(CwcOverlayMessageLines.FormatPhaseMessage(processName + "…"));
            }, force: true);
            SafeLog("Processo avviato: " + processName, false);
        }

        /// <summary>Aggiorna la percentuale globale e conserva il dettaglio del file durante un trasferimento.</summary>
        public void ReportGlobal(int percent, string phase)
        {
            var p = Clamp(percent);
            SafeUi(() =>
            {
                if (!_inTransfer)
                    SetStatus(p, phase);
                else
                    SetStatus(p, null);
            }, force: true);
            if (!string.IsNullOrWhiteSpace(phase))
                SafeLog(phase, false);
        }

        /// <summary>Aggiorna barra + messaggio senza scrivere nel log (fasi intermedie / connessione).</summary>
        public void ReportPhase(int percent, string phase)
        {
            var p = Clamp(percent);
            SafeUi(() =>
            {
                SetStatus(p, phase);
            }, force: true);
        }

        /// <summary>Compatibilità: aggiorna globale e fase.</summary>
        public void Report(int percent, string message)
        {
            ReportGlobal(percent, message);
        }

        /// <summary>Inizializza il conteggio dei file nel tratto di avanzamento del trasferimento.</summary>
        public void BeginTransfer(string operation, int totalFiles, int globalStartPercent, int globalEndPercent)
        {
            _transferOperation = operation ?? "Transfer";
            _transferTotal = Math.Max(0, totalFiles);
            _transferCurrent = 0;
            _globalStart = Clamp(globalStartPercent);
            _globalEnd = Clamp(globalEndPercent);
            if (_globalEnd < _globalStart) _globalEnd = _globalStart;
            _inTransfer = true;
            SafeUi(() =>
            {
                SetStatus(_globalStart, _transferOperation + Environment.NewLine + "0/" + _transferTotal);
            }, force: true);
            SafeLog(_transferOperation + ": trasferimento avviato (" + _transferTotal + " file).", false);
        }

        /// <summary>Mostra il file corrente e i byte trasferiti senza aggiungere righe al log.</summary>
        public void ReportByteProgress(string fileName, long transferred, long total, double reportedPercent = -1)
        {
            if (!_inTransfer) return;
            var filePct = 0.0;
            if (total > 0 && (transferred > 0 || reportedPercent < 0))
                filePct = Math.Max(0, Math.Min(100, 100.0 * transferred / total));
            else if (reportedPercent >= 0)
                filePct = Math.Min(100, reportedPercent);
            var completed = Math.Max(0, _transferCurrent);
            var totalFiles = Math.Max(1, _transferTotal);
            var localPct = (completed + filePct / 100.0) * 100.0 / totalFiles;
            var global = _globalStart + (int)Math.Round((_globalEnd - _globalStart) * localPct / 100.0);
            var pctText = total > 0 || reportedPercent >= 0 ? ((int)Math.Round(filePct)) + "%" : "Totale non disponibile";
            var sizeText = total > 0
                ? " (" + FormatBytes(transferred) + "/" + FormatBytes(total) + ")"
                : transferred > 0 ? " (" + FormatBytes(transferred) + ")" : "";
            var statusText = _transferOperation + " " + (completed + 1) + "/" + _transferTotal
                + Environment.NewLine + fileName
                + Environment.NewLine + pctText + sizeText;
            SafeUi(() =>
            {
                if (_inTransfer)
                    SetStatus(global, statusText);
            }, force: false);
        }

        /// <summary>Mostra il file completato e aggiorna l’avanzamento complessivo del trasferimento.</summary>
        public void ReportFile(string relativeOrFilePath)
        {
            _transferCurrent++;
            var total = Math.Max(1, _transferTotal);
            if (_transferCurrent > total) total = _transferCurrent;
            var localPct = (int)Math.Round(100.0 * _transferCurrent / total);
            var global = _globalStart + (_globalEnd - _globalStart) * localPct / 100;
            var statusText = _transferOperation + " " + _transferCurrent + "/" + _transferTotal
                + Environment.NewLine + relativeOrFilePath;
            SafeUi(() =>
            {
                SetStatus(global, statusText);
            }, force: true);
        }

        /// <summary>
        /// Aggiorna la percentuale globale durante il push Git.
        /// </summary>
        public void ReportGitPushProgress(int rangeStart, int rangeEnd, string phase, int phasePercent)
        {
            var pct = Clamp(phasePercent);
            var phaseKey = (phase ?? "").Trim();
            int baseLocal;
            int spanLocal;
            if (phaseKey.IndexOf("Compressing", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                baseLocal = 0;
                spanLocal = 15;
            }
            else if (phaseKey.IndexOf("Writing", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                baseLocal = 15;
                spanLocal = 75;
            }
            else if (phaseKey.IndexOf("Resolving", StringComparison.OrdinalIgnoreCase) >= 0
                || phaseKey.IndexOf("Receiving", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                baseLocal = 90;
                spanLocal = 10;
            }
            else
            {
                baseLocal = 0;
                spanLocal = 100;
            }
            var local = baseLocal + pct * spanLocal / 100;
            var start = Clamp(rangeStart);
            var end = Clamp(rangeEnd);
            if (end < start) end = start;
            var global = start + (end - start) * local / 100;
            var shortPhase = phaseKey;
            if (shortPhase.EndsWith(" objects", StringComparison.OrdinalIgnoreCase))
                shortPhase = shortPhase.Substring(0, shortPhase.Length - " objects".Length);
            var status = "Git push"
                + Environment.NewLine + shortPhase + " " + pct + "%";
            ReportPhase(global, status);
        }

        /// <summary>Completa il tratto di avanzamento riservato al trasferimento.</summary>
        public void EndTransfer(string summary = null)
        {
            _inTransfer = false;
            SafeUi(() =>
            {
                SetStatus(_globalEnd, summary);
            }, force: true);
            if (!string.IsNullOrWhiteSpace(summary))
                SafeLog("Trasferimento: " + summary, false);
        }

        /// <summary>Nasconde l’avanzamento e registra il completamento nel footer e nel log.</summary>
        public void EndSuccess(string message = "Completato")
        {
            _inTransfer = false;
            SafeUi(() =>
            {
                _setIdleStatus?.Invoke(message);
                _statusBar.HideProgress();
            }, force: true);
            SafeLog("========== RISULTATO FINALE: " + message + " — COMPLETATO ==========", false);
            IsBusy = false;
        }

        /// <summary>Nasconde l’avanzamento e registra l’errore nel footer e nel log.</summary>
        public void EndFailure(string message)
        {
            _inTransfer = false;
            SafeUi(() =>
            {
                _setIdleStatus?.Invoke(message);
                _statusBar.HideProgress();
            }, force: true);
            SafeLog("========== RISULTATO FINALE: ERRORE — " + message + " ==========", true);
            IsBusy = false;
        }

        /// <summary>Interrompe gli aggiornamenti e ripristina lo stato di riposo.</summary>
        public void ResetIdle(string message = "Pronto")
        {
            _inTransfer = false;
            SafeUi(() =>
            {
                _setIdleStatus?.Invoke(message);
                _statusBar.HideProgress();
            }, force: true);
            IsBusy = false;
        }

        /// <summary>Mostra la percentuale e formatta il testo della fase quando viene aggiornato.</summary>
        private void SetStatus(int percent, string phase)
        {
            var message = string.IsNullOrWhiteSpace(phase) ? null : CwcOverlayMessageLines.FormatPhaseMessage(phase);
            _statusBar.ShowProgress(Clamp(percent), message);
        }

        private static int Clamp(int percent)
        {
            if (percent < 0) return 0;
            if (percent > 100) return 100;
            return percent;
        }

        private static string FormatBytes(long bytes)
        {
            if (bytes < 1024) return bytes + " B";
            if (bytes < 1024 * 1024) return (bytes / 1024.0).ToString("0.0") + " KB";
            return (bytes / (1024.0 * 1024.0)).ToString("0.00") + " MB";
        }

        private void SafeLog(string message, bool isError)
        {
            if (_log == null) return;
            SafeUi(() => _log(message, isError), force: true);
        }

        private void SafeUi(Action action, bool force)
        {
            if (action == null) return;
            if (!force && _uiThrottle.ElapsedMilliseconds < UiThrottleMs)
                return;
            if (!force)
                _uiThrottle.Restart();
            if (_dispatcher != null && !_dispatcher.CheckAccess())
            {
                if (force)
                {
                    try
                    {
                        _dispatcher.Invoke(action);
                    }
                    catch (TargetInvocationException ex)
                    {
                        if (ex.InnerException != null)
                            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                        throw;
                    }
                }
                else
                    _dispatcher.BeginInvoke(action);
            }
            else
                action();
        }
    }
}

