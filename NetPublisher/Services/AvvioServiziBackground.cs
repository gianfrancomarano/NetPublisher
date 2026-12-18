using System;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Threading;
using CheckUpdate;

namespace NetPublisher.Services
{
    /// <summary>Servizi avvio in parallelo (CheckUpdate) senza bloccare splash/UI.</summary>
    public static class AvvioServiziBackground
    {
        private static Task _checkUpdateTask;
        private static readonly object Sync = new object();

        public static void AvviaCheckUpdateInParallelo()
        {
            lock (Sync)
            {
                if (_checkUpdateTask != null)
                    return;
                _checkUpdateTask = Task.Run(() =>
                {
                    try
                    {
                        CheckUpdateClient.VerificaSilenziosa(
                            Assembly.GetExecutingAssembly(),
                            App.CodiceProdotto);
                    }
                    catch
                    {
                        // silenzio
                    }
                });
            }
        }

        public static void QuandoCheckUpdateCompletato(Dispatcher dispatcher, Action seDisponibile)
        {
            if (dispatcher == null || seDisponibile == null)
                return;
            Task t;
            lock (Sync)
                t = _checkUpdateTask;
            if (t == null)
            {
                AvviaCheckUpdateInParallelo();
                lock (Sync)
                    t = _checkUpdateTask;
            }
            if (t == null)
                return;
            t.ContinueWith(_ =>
            {
                if (!CheckUpdateClient.AggiornamentoDisponibile)
                    return;
                dispatcher.BeginInvoke(seDisponibile);
            }, TaskScheduler.Default);
        }
    }
}
