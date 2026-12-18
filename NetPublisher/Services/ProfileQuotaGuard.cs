using System;

namespace NetPublisher.Services
{
    public static class ProfileQuotaGuard
    {
        public const string LimitMessage =
            "Versione Limitata ad un solo profilo. Attiva la licenza per sbloccare profili illimitati.";
        public const string ExcessProfilesMessage =
            "Versione Limitata ad un solo profilo. Sono presenti più profili. Attiva la licenza dall'header per cambiare profilo.";

        public static bool HasExcessProfiles(ProfileStore store)
        {
            if (store == null) throw new ArgumentNullException("store");
            if (LicenseHost.IsCommercialLicense()) return false;
            return store.ListProfiles().Count > 1;
        }

        public static bool CanCreateProfile(ProfileStore store, out string message)
        {
            message = "";
            if (store == null) throw new ArgumentNullException("store");
            if (LicenseHost.IsCommercialLicense()) return true;
            if (store.ListProfiles().Count >= 1)
            {
                message = LimitMessage;
                return false;
            }
            return true;
        }

        public static void EnsureCanCreate(ProfileStore store)
        {
            string message;
            if (!CanCreateProfile(store, out message))
                throw new InvalidOperationException(message);
        }
    }
}
