using System;
using System.IO;

namespace NetPublisher.Services
{
    public static class PathHelper
    {
        public static string ResolvePath(string baseDirectory, string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return null;
            path = path.Trim();
            if (Path.IsPathRooted(path))
                return Path.GetFullPath(path);
            var root = string.IsNullOrWhiteSpace(baseDirectory)
                ? ProfileStore.GetExecutableDirectory()
                : baseDirectory;
            return Path.GetFullPath(Path.Combine(root, path));
        }

        public static string GetSolutionDirectory(string solutionPath)
        {
            if (string.IsNullOrWhiteSpace(solutionPath))
                return ProfileStore.GetExecutableDirectory();
            var dir = Path.GetDirectoryName(solutionPath);
            return string.IsNullOrWhiteSpace(dir) ? ProfileStore.GetExecutableDirectory() : dir;
        }

        /// <summary>Crea la cartella se manca. Restituisce true se è stata creata ora.</summary>
        public static bool EnsureDirectory(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath))
                return false;
            if (Directory.Exists(fullPath))
                return false;
            Directory.CreateDirectory(fullPath);
            return true;
        }
    }
}
