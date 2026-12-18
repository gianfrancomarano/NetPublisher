using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace NetPublisher.Services
{
    public sealed class ProcessResult
    {
        public int ExitCode { get; set; }
        public string Output { get; set; }
        public bool Success => ExitCode == 0;
    }

    public static class ProcessRunner
    {
        public static Task<ProcessResult> RunAsync(
            string fileName,
            string arguments,
            string workingDirectory,
            Action<string> onLine,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            return RunAsync(fileName, arguments, workingDirectory, onLine, null, cancellationToken);
        }

        public static Task<ProcessResult> RunAsync(
            string fileName,
            string arguments,
            string workingDirectory,
            Action<string> onLine,
            IDictionary<string, string> extraEnvironment,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            return Task.Run(() =>
            {
                var psi = CreateStartInfo(fileName, arguments, workingDirectory, extraEnvironment);
                var output = new StringBuilder();
                using (var process = new Process { StartInfo = psi, EnableRaisingEvents = true })
                {
                    DataReceivedEventHandler handler = (s, e) =>
                    {
                        if (e.Data == null) return;
                        lock (output) output.AppendLine(e.Data);
                        try { onLine?.Invoke(e.Data); } catch { }
                    };
                    process.OutputDataReceived += handler;
                    process.ErrorDataReceived += handler;
                    process.Start();
                    process.BeginOutputReadLine();
                    process.BeginErrorReadLine();
                    WaitProcess(process, cancellationToken);
                    return new ProcessResult
                    {
                        ExitCode = process.ExitCode,
                        Output = output.ToString()
                    };
                }
            }, cancellationToken);
        }

        /// <summary>
        /// Come RunAsync, ma spezza anche su CR (\r) così git push --progress aggiorna la UI in tempo reale.
        /// </summary>
        public static Task<ProcessResult> RunWithCrProgressAsync(
            string fileName,
            string arguments,
            string workingDirectory,
            Action<string> onLogLine,
            Action<string> onProgressLine,
            IDictionary<string, string> extraEnvironment,
            CancellationToken cancellationToken = default(CancellationToken))
        {
            return Task.Run(() =>
            {
                var psi = CreateStartInfo(fileName, arguments, workingDirectory, extraEnvironment);
                var output = new StringBuilder();
                using (var process = new Process { StartInfo = psi })
                {
                    process.Start();
                    var stdoutDone = new ManualResetEventSlim(false);
                    var stderrDone = new ManualResetEventSlim(false);
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try { ReadReaderCr(process.StandardOutput, output, onLogLine, onProgressLine); }
                        catch { }
                        finally { stdoutDone.Set(); }
                    });
                    ThreadPool.QueueUserWorkItem(_ =>
                    {
                        try { ReadReaderCr(process.StandardError, output, onLogLine, onProgressLine); }
                        catch { }
                        finally { stderrDone.Set(); }
                    });
                    WaitProcess(process, cancellationToken);
                    stdoutDone.Wait(3000);
                    stderrDone.Wait(3000);
                    return new ProcessResult
                    {
                        ExitCode = process.ExitCode,
                        Output = output.ToString()
                    };
                }
            }, cancellationToken);
        }

        private static ProcessStartInfo CreateStartInfo(
            string fileName,
            string arguments,
            string workingDirectory,
            IDictionary<string, string> extraEnvironment)
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                WorkingDirectory = workingDirectory ?? "",
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            RemoveInheritedBuildProperties(psi);
            ApplyExtraEnvironment(psi, extraEnvironment);
            return psi;
        }

        private static void WaitProcess(Process process, CancellationToken cancellationToken)
        {
            while (!process.HasExited)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    try { process.Kill(); } catch { }
                    cancellationToken.ThrowIfCancellationRequested();
                }
                Thread.Sleep(80);
            }
            process.WaitForExit();
        }

        private static void ReadReaderCr(
            StreamReader reader,
            StringBuilder output,
            Action<string> onLogLine,
            Action<string> onProgressLine)
        {
            if (reader == null) return;
            var line = new StringBuilder();
            while (true)
            {
                var v = reader.Read();
                if (v < 0) break;
                var c = (char)v;
                if (c == '\r' || c == '\n')
                {
                    FlushCrLine(line, output, onLogLine, onProgressLine);
                }
                else
                    line.Append(c);
            }
            FlushCrLine(line, output, onLogLine, onProgressLine);
        }

        private static void FlushCrLine(
            StringBuilder line,
            StringBuilder output,
            Action<string> onLogLine,
            Action<string> onProgressLine)
        {
            if (line.Length == 0) return;
            var text = line.ToString().Trim();
            line.Clear();
            if (text.Length == 0) return;
            lock (output) output.AppendLine(text);
            var looksProgress = text.IndexOf('%') >= 0
                && (text.IndexOf("objects", StringComparison.OrdinalIgnoreCase) >= 0
                    || text.IndexOf("deltas", StringComparison.OrdinalIgnoreCase) >= 0);
            if (looksProgress)
            {
                try { onProgressLine?.Invoke(text); } catch { }
            }
            else
            {
                try { onLogLine?.Invoke(text); } catch { }
            }
        }

        private static void ApplyExtraEnvironment(ProcessStartInfo psi, IDictionary<string, string> extra)
        {
            if (extra == null || extra.Count == 0) return;
            var env = psi.EnvironmentVariables;
            foreach (var kv in extra)
            {
                if (string.IsNullOrWhiteSpace(kv.Key)) continue;
                env[kv.Key] = kv.Value ?? "";
            }
        }

        /// <summary>
        /// Platform/Configuration ereditati dal processo padre (es. NetPublisher x64)
        /// fanno fallire le .slnx con MSB4126 anche se Visual Studio compila.
        /// </summary>
        private static void RemoveInheritedBuildProperties(ProcessStartInfo psi)
        {
            var env = psi.EnvironmentVariables;
            foreach (var name in new[] { "Platform", "Configuration", "PlatformName", "PlatformTarget" })
            {
                if (env.ContainsKey(name))
                    env.Remove(name);
            }
            var toRemove = new List<string>();
            foreach (DictionaryEntry entry in env)
            {
                var key = entry.Key as string;
                if (string.IsNullOrEmpty(key)) continue;
                if (string.Equals(key, "Platform", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(key, "Configuration", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(key, "PlatformName", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(key, "PlatformTarget", StringComparison.OrdinalIgnoreCase))
                    toRemove.Add(key);
            }
            foreach (var key in toRemove)
                env.Remove(key);
        }
    }
}
