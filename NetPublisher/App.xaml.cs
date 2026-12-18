using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using NetPublisher.Services;
using NetPublisher.UI;

namespace NetPublisher
{
    public partial class App : Application
    {
        /// <summary>Codice prodotto SoftStore usato dalla verifica aggiornamenti.</summary>
        internal const string CodiceProdotto = "NETPUBLISHER";

        private const int SwRestore = 9;

        private Mutex _mutexIstanza;
        private bool _mutexAcquisito;

        private void Application_Startup(object sender, StartupEventArgs e)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            if (!ProvaIstanzaUnica())
            {
                Shutdown(0);
                return;
            }
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
                ShowFatal(args.ExceptionObject as Exception, "UnhandledException");
            DispatcherUnhandledException += (_, args) =>
            {
                ShowFatal(args.Exception, "Dispatcher");
                args.Handled = true;
                Shutdown(1);
            };
            try
            {
                TemaFinestra.Attiva();
                _ = AvviaConSplashAsync();
            }
            catch (Exception ex)
            {
                ShowFatal(ex, "Startup");
                Shutdown(1);
            }
        }

        private async Task AvviaConSplashAsync()
        {
            SplashAvvioWindow splash = null;
            try
            {
                splash = new SplashAvvioWindow();
                splash.Show();
                await splash.EseguiAvvioAsync().ConfigureAwait(true);
                if (splash.Errore != null)
                {
                    ShowFatal(splash.Errore, "Startup");
                    Shutdown(1);
                    return;
                }
                var window = new MainWindow();
                MainWindow = window;
                ShutdownMode = ShutdownMode.OnMainWindowClose;
                var mainPronta = new TaskCompletionSource<bool>();
                EventHandler onRendered = null;
                onRendered = (_, __) =>
                {
                    window.ContentRendered -= onRendered;
                    mainPronta.TrySetResult(true);
                };
                window.ContentRendered += onRendered;
                window.Show();
                window.Activate();
                await mainPronta.Task.ConfigureAwait(true);
                splash.Close();
                splash = null;
            }
            catch (Exception ex)
            {
                ShowFatal(ex, "Startup");
                Shutdown(1);
            }
            finally
            {
                if (splash != null)
                {
                    try { splash.Close(); } catch { /* ignore */ }
                }
            }
        }

        /// <summary>Consente una sola istanza: la seconda porta in primo piano quella già aperta.</summary>
        private bool ProvaIstanzaUnica()
        {
            _mutexIstanza = new Mutex(false, @"Local\NetPublisher_SingleInstance");
            try
            {
                _mutexAcquisito = _mutexIstanza.WaitOne(0, false);
            }
            catch (AbandonedMutexException)
            {
                _mutexAcquisito = true;
            }

            if (_mutexAcquisito)
                return true;

            if (!PortaInPrimoPianoIstanzaEsistente())
            {
                MessageBox.Show(
                    "NetPublisher è già in esecuzione.",
                    "NetPublisher",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
            }
            return false;
        }

        /// <summary>Rilascia il mutex di istanza unica alla chiusura.</summary>
        protected override void OnExit(ExitEventArgs e)
        {
            if (_mutexAcquisito && _mutexIstanza != null)
            {
                try { _mutexIstanza.ReleaseMutex(); } catch { /* già rilasciato */ }
            }
            try { _mutexIstanza?.Dispose(); } catch { /* ignore */ }
            _mutexIstanza = null;
            base.OnExit(e);
        }

        /// <summary>Ripristina e porta in primo piano la finestra dell'istanza già aperta.</summary>
        private static bool PortaInPrimoPianoIstanzaEsistente()
        {
            var corrente = Process.GetCurrentProcess();
            foreach (var processo in Process.GetProcessesByName(corrente.ProcessName))
            {
                if (processo.Id == corrente.Id)
                    continue;
                processo.Refresh();
                var handle = processo.MainWindowHandle;
                if (handle == IntPtr.Zero)
                    continue;
                if (IsIconic(handle))
                    ShowWindow(handle, SwRestore);
                SetForegroundWindow(handle);
                return true;
            }
            return false;
        }

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        private static void ShowFatal(Exception ex, string source)
        {
            var text = new StringBuilder();
            text.AppendLine(source + " — " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            text.AppendLine(ex?.ToString() ?? "(eccezione sconosciuta)");
            try
            {
                var dir = GetExeDirectory();
                File.WriteAllText(Path.Combine(dir, "startup-error.log"), text.ToString(), Encoding.UTF8);
            }
            catch { /* best effort */ }
            MessageBox.Show(
                (ex?.Message ?? "Errore sconosciuto.") + "\n\nDettagli in startup-error.log accanto all'exe.",
                "NetPublisher — errore avvio",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
        }

        private static string GetExeDirectory()
        {
            var location = Assembly.GetExecutingAssembly().Location;
            if (!string.IsNullOrWhiteSpace(location))
            {
                var dir = Path.GetDirectoryName(location);
                if (!string.IsNullOrWhiteSpace(dir))
                    return dir;
            }
            return AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }
}
