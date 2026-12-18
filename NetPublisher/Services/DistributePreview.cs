using System.IO;
using NetPublisher.Models;

namespace NetPublisher.Services
{
    /// <summary>Controlla che la cartella Pubblicato contenga file prima di distribuire.</summary>
    public static class DistributePreview
    {
        /// <summary>Vero se la cartella Pubblicato esiste e ha almeno un file da inviare.</summary>
        public static bool PublishFolderHasFiles(SolutionProfile profile)
        {
            var dir = LocalPublishService.TryGetPublishDirectory(profile);
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
                return false;
            return PublishFilterService.ListPublishFiles(dir).Length > 0;
        }
    }
}
