using System;
using System.Threading;
using System.Threading.Tasks;
using AgentAiHelper.Models;
using AgentAiHelper.Services;
using SoftStoreHelper;

namespace NetPublisher.Services
{
    internal static class SoftStoreAiHost
    {
        public const string CodiceApp = LicenseHost.DefaultCodiceApp;
        public const string DefaultSoftStoreUrl = LicenseHost.DefaultSoftStoreUrl;

        /// <summary>
        /// Config AI completa: preferenze locali (URL+modello+chiave) vincono;
        /// altrimenti in prova SoftStore REST (JSON completo in RAM). Niente URL/modello inventati sull'host.
        /// </summary>
        public static async Task<ConsultaAiConfig> ResolveConfigAsync(
            ConsultaAiConfig locale,
            CancellationToken cancellationToken)
        {
            var local = locale ?? new ConsultaAiConfig();
            if (ConfigUtenteCompleta(local))
            {
                local.OrigineCredenziali = OrigineCredenzialiConsultaAi.Utente;
                return local;
            }

            if (LicenseHost.IsCommercialLicense())
            {
                local.OrigineCredenziali = OrigineCredenzialiConsultaAi.Utente;
                return local;
            }

            var proof = TryBuildProof();
            if (proof == null)
                return local;

            try
            {
                var client = new AiCredentialsClient(LicenseHost.ClientOptions());
                return await ConsultaAiConfigDaSoftStore.RisolviAsync(
                    client, proof, local, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                return local;
            }
        }

        public static bool ConfigUtenteCompleta(ConsultaAiConfig cfg) =>
            cfg != null
            && !string.IsNullOrWhiteSpace(cfg.BaseUrl)
            && !string.IsNullOrWhiteSpace(cfg.ModelId)
            && !string.IsNullOrWhiteSpace(cfg.ApiKey);

        private static HostLicenseProofRequest TryBuildProof()
        {
            var local = LicenseHost.LoadLocal();
            var key = (local.Snapshot != null ? local.Snapshot.Attivazione.ChiaveAttivazione : null) ?? "";
            key = key.Trim();
            if (string.IsNullOrWhiteSpace(key) && local.Contract != null)
                key = (local.Contract.ChiaveAttivazione ?? "").Trim();
            if (string.IsNullOrWhiteSpace(key))
                return null;
            var machineId = LicenseHost.MachineId;
            if (local.Snapshot != null && !string.IsNullOrWhiteSpace(local.Snapshot.Attivazione.MacchinaId))
                machineId = local.Snapshot.Attivazione.MacchinaId.Trim();
            return new HostLicenseProofRequest
            {
                ProductCode = LicenseHost.CodiceApp,
                LicenseKey = key,
                IdMacchina = machineId
            };
        }
    }
}
