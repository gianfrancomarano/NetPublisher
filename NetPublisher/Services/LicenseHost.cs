using System;
using System.Windows;
using SoftStoreHelper;
using SoftStoreHelper.Config;
using SoftStoreWPFHelper;

namespace NetPublisher.Services
{
    /// <summary>Collega licenza e archivio di NetPublisher ai servizi SoftStore e alla finestra condivisa.</summary>
    public static class LicenseHost
    {
        public const string DefaultCodiceApp = "NETPUBLISHER";
        public const string DefaultSoftStoreUrl = "https://app.unpuntoinformatico.it/";
        public const string UnlicensedMessage = "Versione Limitata ad un solo profilo";

        public static string CodiceApp
        {
            get
            {
                var code = AppSettingsDocumento.Carica().Sezione("Prodotto").Proprieta("Codice", DefaultCodiceApp);
                return string.IsNullOrWhiteSpace(code) ? DefaultCodiceApp : code.Trim();
            }
        }

        public static string SoftStoreBaseUrl
        {
            get
            {
                var url = AppSettingsDocumento.Carica().Sezione("SoftStore").Proprieta("BaseUrl", DefaultSoftStoreUrl);
                if (string.IsNullOrWhiteSpace(url)) url = DefaultSoftStoreUrl;
                return url.Trim().TrimEnd('/');
            }
        }

        public static string MachineId
        {
            get
            {
                var name = (Environment.MachineName ?? "").Trim();
                return name.Length > 0 ? name : "UNKNOWN";
            }
        }

        public static string ResolveKeyDirectory()
        {
            return LicenseDbStore.LicenseShadowDirectory;
        }

        public static LicenseKeyFileStore CreateStore()
        {
            LicenseDbStore.MaterializzaShadow(CodiceApp);
            return new LicenseKeyFileStore(ResolveKeyDirectory());
        }

        public static LicenseDeliveryCryptoOptions Crypto()
        {
            return new LicenseDeliveryCryptoOptions { DeliveryKeyBase64 = SoftStoreCryptoKeys.DeliveryKeyBase64 };
        }

        public static SoftStoreClientOptions ClientOptions()
        {
            return new SoftStoreClientOptions { BaseUrl = SoftStoreBaseUrl };
        }

        public static LicenseLocalLoadResult LoadLocal()
        {
            var store = CreateStore();
            var local = LicenseLocalFileLoader.Load(store, CodiceApp, Crypto(), MachineId);
            if (local.Validity != LicenseOfflineValidity.MachineMismatch)
                return local;
            try { store.DeleteKeyFile(CodiceApp); }
            catch { }
            try { LicenseDbStore.Cancella(CodiceApp); }
            catch { }
            PendingWorkstationAuthPrompt = true;
            PendingWorkstationAuthMessage = string.IsNullOrWhiteSpace(local.Message)
                ? "Questa licenza è associata a un'altra macchina. Il file locale è stato rimosso."
                : local.Message.Trim() + " Il file locale è stato rimosso.";
            return new LicenseLocalLoadResult
            {
                Validity = LicenseOfflineValidity.NoLicenseFile,
                Message = UnlicensedMessage
            };
        }

        /// <summary>True se LoadLocal ha rilevato licenza di un altro PC (prompt UI da mostrare a MainWindow pronta).</summary>
        public static bool PendingWorkstationAuthPrompt { get; private set; }

        public static string PendingWorkstationAuthMessage { get; private set; } = "";

        /// <summary>Chiede se autenticare questa postazione dopo un MachineMismatch. Una sola volta per sessione.</summary>
        /// <returns>Reason da passare alla finestra stato licenza, oppure null se l’utente rifiuta/non c’è pending.</returns>
        public static string OfferWorkstationAuthIfPending(Window owner)
        {
            if (!PendingWorkstationAuthPrompt)
                return null;
            PendingWorkstationAuthPrompt = false;
            var msg = string.IsNullOrWhiteSpace(PendingWorkstationAuthMessage)
                ? "La licenza non è valida su questa postazione."
                : PendingWorkstationAuthMessage;
            PendingWorkstationAuthMessage = "";
            MessageBoxResult answer;
            try
            {
                answer = MessageBox.Show(
                    owner,
                    msg + "\n\nVuoi autenticare NetPublisher su questa postazione ora?",
                    "Licenza — altra postazione",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
            }
            catch
            {
                return null;
            }
            if (answer != MessageBoxResult.Yes)
                return null;
            return "Questa postazione non coincide con quella della licenza precedente. "
                + "Usa «Attiva su questa postazione» (chiave SoftStore + OTP se richiesto) oppure importa il file .key.";
        }

        /// <summary>Prepara il riepilogo NetPublisher e il messaggio sul limite dei profili.</summary>
        public static LicenseStatusInfo GetStatus()
        {
            var local = LoadLocal();
            var message = local.IsUsable
                ? (string.IsNullOrWhiteSpace(local.Message) ? "Licenza attiva" : local.Message.Trim())
                : (ProfileQuotaGuard.HasExcessProfiles(new ProfileStore()) ? UnlicensedMessage : "");
            return LicenseStatusInfo.FromLocal(local, local.IsUsable, message);
        }

        public static bool IsCommercialLicense()
        {
            var local = LoadLocal();
            return local.IsUsable && !TrialActivationPolicy.IsTrialLicense(local);
        }

        public static string BuildBenvenutoUrl()
        {
            var helper = new AttivazioneHelper(SoftStoreBaseUrl);
            return helper.BuildBenvenutoUrl(CodiceApp, MachineId, null, Environment.MachineName, "");
        }

        /// <summary>Configura il dialogo condiviso e il salvataggio della licenza nel database NetPublisher.</summary>
        public static SoftStoreWPFHelper.SoftStoreActivationHost CreateActivationHost()
        {
            return new SoftStoreWPFHelper.SoftStoreActivationHost
            {
                CodiceApp = CodiceApp,
                ProductDisplayName = "NetPublisher",
                MachineIdProvider = () => MachineId,
                CreateStore = CreateStore,
                CreateActivationClient = () => new ProductActivationClient(ClientOptions()),
                CreateOtpClient = () => new OtpAuthClient(ClientOptions()),
                BuildBenvenutoUrl = BuildBenvenutoUrl,
                OnLicenseInstalled = _ => LicenseDbStore.PersistiDaShadow(CodiceApp),
                ShowMessage = (msg, title, icon) =>
                    MessageBox.Show(msg, title, MessageBoxButton.OK, icon)
            };
        }

        /// <summary>Importa e salva la licenza nel database NetPublisher.</summary>
        public static EncryptedLicenseImportResult ImportKeyFile(string sourcePath) =>
            SoftStoreLicenseFileImport.ImportKeyFile(sourcePath, CodiceApp, MachineId, CreateStore, Crypto(),
                () => LicenseDbStore.PersistiDaShadow(CodiceApp));

        /// <summary>Mostra il dialogo condiviso e chiude NetPublisher dopo un’attivazione riuscita.</summary>
        public static void MostraAttivazione(Window owner) =>
            MostraAttivazione(owner, null);

        /// <summary>Attivazione / autenticazione postazione, con testo guida opzionale (es. cambio PC).</summary>
        public static void MostraAttivazione(Window owner, string reason)
        {
            try
            {
                var dialog = new SoftStoreWPFHelper.SoftStoreActivationWindow(
                    CreateActivationHost(),
                    requireActivation: false,
                    reason: reason)
                {
                    Owner = owner,
                    WindowStartupLocation = owner != null
                        ? WindowStartupLocation.CenterOwner
                        : WindowStartupLocation.CenterScreen
                };
                dialog.ShowDialog();
                if (dialog.RequiresRestartAfterLicenseInstall
                    && Application.Current != null)
                    Application.Current.Shutdown(0);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    owner,
                    "Impossibile aprire l'attivazione licenza:\n" + ex.Message,
                    "NetPublisher",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

    }
}
