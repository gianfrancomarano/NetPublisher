using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FluentFTP;
using NetPublisher.Models;
using NetPublisher.UI;
using FtpProfile = NetPublisher.Models.FtpConfig;

namespace NetPublisher.Services
{
    public sealed class FtpFileManagerService
    {
        public IList<FtpExplorerItem> List(string remotePath, FtpProfile ftp)
        {
            if (ftp == null) throw new ArgumentNullException(nameof(ftp));
            Validate(ftp);
            var path = FtpConnection.NormalizeRemotePath(remotePath);
            using (var client = CreateClient(ftp))
            {
                client.Connect();
                try
                {
                    var items = client.GetListing(path) ?? Array.Empty<FtpListItem>();
                    return items
                        .Where(i => i != null)
                        .Select(i => ToItem(path, i))
                        .Where(i => i != null)
                        .OrderByDescending(i => i.IsDirectory)
                        .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
                finally
                {
                    if (client.IsConnected) client.Disconnect();
                }
            }
        }

        public void CreateDirectory(FtpProfile ftp, string remotePath)
        {
            Execute(ftp, client => client.CreateDirectory(FtpConnection.NormalizeRemotePath(remotePath), true));
        }

        public void Delete(FtpProfile ftp, FtpExplorerItem item)
        {
            Delete(ftp, new[] { item }, null);
        }

        public void Delete(FtpProfile ftp, IList<FtpExplorerItem> items, ProcessProgress progress)
        {
            if (items == null || items.Count == 0) return;
            Execute(ftp, client =>
            {
                progress?.BeginTransfer("Elimina", items.Count, 10, 95);
                foreach (var item in items)
                {
                    if (item == null) continue;
                    var path = FtpConnection.NormalizeRemotePath(item.FullPath);
                    if (item.IsDirectory) client.DeleteDirectory(path);
                    else client.DeleteFile(path);
                    progress?.ReportFile(item.Name);
                }
                progress?.EndTransfer("Eliminati " + items.Count + " elementi");
            });
        }

        public void Rename(FtpProfile ftp, string oldPath, string newPath)
        {
            Move(ftp, oldPath, newPath);
        }

        public void Move(FtpProfile ftp, string sourcePath, string targetPath)
        {
            Execute(ftp, client =>
            {
                var source = FtpConnection.NormalizeRemotePath(sourcePath);
                var target = FtpConnection.NormalizeRemotePath(targetPath);
                if (client.DirectoryExists(source))
                    client.MoveDirectory(source, target, FtpRemoteExists.Overwrite);
                else
                    client.MoveFile(source, target, FtpRemoteExists.Overwrite);
            });
        }

        /// <returns>null se ok; messaggio informativo se il server non supporta CHMOD.</returns>
        public string TryChangePermissions(FtpProfile ftp, string remotePath, string permissions)
        {
            if (string.IsNullOrWhiteSpace(permissions)) throw new InvalidOperationException("Permessi non validi.");
            string warning = null;
            Execute(ftp, client =>
            {
                var path = FtpConnection.NormalizeRemotePath(remotePath);
                var reply = client.Execute("SITE CHMOD " + permissions.Trim() + " " + path);
                if (!reply.Success)
                {
                    warning = "Il server FTP non supporta SITE CHMOD (comune su IIS/Windows hosting). "
                        + "I permessi non sono stati modificati; upload e download restano disponibili.";
                }
            });
            return warning;
        }

        public void ChangePermissions(FtpProfile ftp, string remotePath, string permissions)
        {
            var warning = TryChangePermissions(ftp, remotePath, permissions);
            if (!string.IsNullOrWhiteSpace(warning))
                throw new InvalidOperationException(warning);
        }

        public void UploadFile(FtpProfile ftp, string localFilePath, string remoteDirectory)
        {
            UploadLocalItems(ftp, new[] { localFilePath }, remoteDirectory, null);
        }

        public void UploadLocalItems(FtpProfile ftp, IList<string> localPaths, string remoteDirectory, ProcessProgress progress)
        {
            if (localPaths == null || localPaths.Count == 0)
                throw new InvalidOperationException("Nessun file o cartella da caricare.");
            Execute(ftp, client =>
            {
                var remoteDir = FtpConnection.NormalizeRemotePath(remoteDirectory);
                if (remoteDir != "/") client.CreateDirectory(remoteDir, true);
                var jobs = new List<UploadJob>();
                var remoteDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { remoteDir };
                foreach (var path in localPaths)
                {
                    if (string.IsNullOrWhiteSpace(path)) continue;
                    if (Directory.Exists(path))
                    {
                        var folderName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                        var target = CombineRemote(remoteDir, folderName);
                        remoteDirs.Add(target);
                        CollectLocalDirectory(path, target, jobs, remoteDirs);
                    }
                    else if (File.Exists(path))
                        jobs.Add(new UploadJob(path, CombineRemote(remoteDir, Path.GetFileName(path))));
                    else
                        throw new FileNotFoundException("Percorso locale non trovato.", path);
                }
                if (jobs.Count == 0 && remoteDirs.Count <= 1)
                    throw new InvalidOperationException("Nessun file o cartella da caricare.");
                foreach (var dir in remoteDirs.OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
                {
                    if (dir != "/") client.CreateDirectory(dir, true);
                }
                progress?.BeginTransfer("Upload", Math.Max(1, jobs.Count), 10, 95);
                foreach (var job in jobs)
                {
                    var total = 0L;
                    try { total = new FileInfo(job.LocalFile).Length; } catch { }
                    var name = Path.GetFileName(job.LocalFile);
                    progress?.ReportByteProgress(name, 0, total);
                    FtpUploadService.UploadStable(client, ftp, job.LocalFile, job.RemoteFile, name, total, progress, null);
                    progress?.ReportFile(job.RemoteFile);
                }
                progress?.EndTransfer("Upload completato (" + jobs.Count + " file)");
            });
        }

        public void DownloadFile(FtpProfile ftp, string remoteFilePath, string localDirectory)
        {
            DownloadRemoteItems(ftp, new[]
            {
                new FtpExplorerItem
                {
                    Name = Path.GetFileName(remoteFilePath.Replace('\\', '/')),
                    FullPath = remoteFilePath,
                    IsDirectory = false
                }
            }, localDirectory, null);
        }

        public void DownloadRemoteItems(FtpProfile ftp, IList<FtpExplorerItem> items, string localDirectory, ProcessProgress progress)
        {
            if (items == null || items.Count == 0)
                throw new InvalidOperationException("Nessun file o cartella da scaricare.");
            if (string.IsNullOrWhiteSpace(localDirectory))
                throw new InvalidOperationException("Cartella locale non valida.");
            Directory.CreateDirectory(localDirectory);
            Execute(ftp, client =>
            {
                var jobs = new List<DownloadJob>();
                foreach (var item in items)
                {
                    if (item == null) continue;
                    if (item.IsDirectory)
                    {
                        var localRoot = Path.Combine(localDirectory, item.Name);
                        Directory.CreateDirectory(localRoot);
                        CollectRemoteDirectory(client, item.FullPath, localRoot, jobs);
                    }
                    else
                        jobs.Add(new DownloadJob(item.FullPath, Path.Combine(localDirectory, item.Name)));
                }
                if (jobs.Count == 0)
                {
                    progress?.BeginTransfer("Download", 1, 10, 95);
                    progress?.ReportFile(localDirectory);
                    progress?.EndTransfer("Download completato (cartelle)");
                    return;
                }
                progress?.BeginTransfer("Download", jobs.Count, 10, 95);
                foreach (var job in jobs)
                {
                    var dir = Path.GetDirectoryName(job.LocalFile);
                    if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
                    var total = 0L;
                    try
                    {
                        var size = client.GetFileSize(job.RemoteFile);
                        if (size > 0) total = size;
                    }
                    catch { }
                    var name = Path.GetFileName(job.LocalFile);
                    progress?.ReportByteProgress(name, 0, total);
                    var status = client.DownloadFile(
                        job.LocalFile,
                        job.RemoteFile,
                        FtpLocalExists.Overwrite,
                        FtpVerify.None,
                        p => OnFtpProgress(progress, name, p, total));
                    if (status == FtpStatus.Failed)
                        throw new InvalidOperationException("Download fallito: " + job.RemoteFile);
                    progress?.ReportFile(job.RemoteFile);
                }
                progress?.EndTransfer("Download completato (" + jobs.Count + " file)");
            });
        }

        public void Copy(FtpProfile ftp, FtpExplorerItem source, string targetDirectory)
        {
            Copy(ftp, source, targetDirectory, null);
        }

        public void Copy(FtpProfile ftp, FtpExplorerItem source, string targetDirectory, ProcessProgress progress)
        {
            if (source == null) throw new ArgumentNullException(nameof(source));
            Execute(ftp, client =>
            {
                var targetDir = FtpConnection.NormalizeRemotePath(targetDirectory);
                if (targetDir != "/") client.CreateDirectory(targetDir, true);
                var targetPath = CombineRemote(targetDir, source.Name);
                progress?.BeginTransfer("Copia", 1, 10, 95);
                if (source.IsDirectory)
                    CopyDirectory(client, ftp, source.FullPath, targetPath);
                else
                    CopyFile(client, ftp, source.FullPath, targetPath);
                progress?.ReportFile(source.Name);
                progress?.EndTransfer("Copia completata");
            });
        }

        private static void CopyDirectory(FtpClient client, FtpProfile ftp, string sourceDir, string targetDir)
        {
            var src = FtpConnection.NormalizeRemotePath(sourceDir);
            var dst = FtpConnection.NormalizeRemotePath(targetDir);
            client.CreateDirectory(dst, true);
            var items = client.GetListing(src) ?? Array.Empty<FtpListItem>();
            foreach (var item in items)
            {
                if (item == null || item.Name == "." || item.Name == "..") continue;
                var sourceItem = NormalizeListedPath(src, item);
                var targetItem = CombineRemote(dst, item.Name);
                if (item.Type == FtpObjectType.Directory)
                    CopyDirectory(client, ftp, sourceItem, targetItem);
                else if (item.Type == FtpObjectType.File)
                    CopyFile(client, ftp, sourceItem, targetItem);
            }
        }

        private static void CopyFile(FtpClient client, FtpProfile ftp, string sourceFile, string targetFile)
        {
            var temp = Path.GetTempFileName();
            try
            {
                var src = FtpConnection.NormalizeRemotePath(sourceFile);
                var dst = FtpConnection.NormalizeRemotePath(targetFile);
                var dl = client.DownloadFile(temp, src, FtpLocalExists.Overwrite, FtpVerify.None);
                if (dl == FtpStatus.Failed) throw new InvalidOperationException("Download temporaneo fallito: " + src);
                var name = Path.GetFileName(dst);
                var total = 0L;
                try { total = new FileInfo(temp).Length; } catch { }
                FtpUploadService.UploadStable(client, ftp, temp, dst, name, total, null, null);
            }
            finally
            {
                try { File.Delete(temp); } catch { }
            }
        }

        private static FtpExplorerItem ToItem(string parent, FtpListItem item)
        {
            if (item == null) return null;
            var name = (item.Name ?? "").Trim();
            if (name == "." || name == ".." || name.Length == 0) return null;
            return new FtpExplorerItem
            {
                Name = name,
                FullPath = NormalizeListedPath(parent, item),
                IsDirectory = item.Type == FtpObjectType.Directory,
                Size = item.Size < 0 ? 0 : item.Size,
                Modified = item.Modified == DateTime.MinValue ? (DateTime?)null : item.Modified,
                Permissions = item.RawPermissions ?? ""
            };
        }

        private static string NormalizeListedPath(string parent, FtpListItem item)
        {
            if (item == null) return "/";
            if (!string.IsNullOrWhiteSpace(item.FullName))
            {
                var full = item.FullName.Trim().Replace('\\', '/');
                if (!full.StartsWith("/")) full = "/" + full;
                return FtpConnection.NormalizeRemotePath(full);
            }
            if (parent == "/") return FtpConnection.NormalizeRemotePath("/" + item.Name.TrimStart('/'));
            return FtpConnection.NormalizeRemotePath(parent.TrimEnd('/') + "/" + item.Name.TrimStart('/'));
        }

        private static void CollectLocalDirectory(string localDir, string remoteDir, List<UploadJob> jobs, HashSet<string> remoteDirs)
        {
            var remoteRoot = FtpConnection.NormalizeRemotePath(remoteDir);
            remoteDirs.Add(remoteRoot);
            foreach (var dir in Directory.GetDirectories(localDir, "*", SearchOption.AllDirectories))
            {
                var relative = dir.Substring(localDir.Length).TrimStart('\\', '/').Replace('\\', '/');
                remoteDirs.Add(CombineRemote(remoteRoot, relative));
            }
            foreach (var file in Directory.GetFiles(localDir, "*", SearchOption.AllDirectories))
            {
                var relative = file.Substring(localDir.Length).TrimStart('\\', '/').Replace('\\', '/');
                jobs.Add(new UploadJob(file, CombineRemote(remoteRoot, relative)));
            }
        }

        private static void CollectRemoteDirectory(FtpClient client, string remoteDir, string localDir, List<DownloadJob> jobs)
        {
            var src = FtpConnection.NormalizeRemotePath(remoteDir);
            Directory.CreateDirectory(localDir);
            var items = client.GetListing(src) ?? Array.Empty<FtpListItem>();
            foreach (var item in items)
            {
                if (item == null || item.Name == "." || item.Name == "..") continue;
                var remoteItem = NormalizeListedPath(src, item);
                var localItem = Path.Combine(localDir, item.Name);
                if (item.Type == FtpObjectType.Directory)
                    CollectRemoteDirectory(client, remoteItem, localItem, jobs);
                else if (item.Type == FtpObjectType.File)
                    jobs.Add(new DownloadJob(remoteItem, localItem));
            }
        }

        /// <summary>Mostra i byte e la percentuale comunicati dal trasferimento FTP.</summary>
        private static void OnFtpProgress(ProcessProgress progress, string displayName, FtpProgress p, long fallbackTotal)
        {
            if (progress == null || p == null) return;
            progress.ReportByteProgress(displayName, p.TransferredBytes, fallbackTotal, p.Progress);
        }

        private sealed class UploadJob
        {
            public UploadJob(string localFile, string remoteFile)
            {
                LocalFile = localFile;
                RemoteFile = remoteFile;
            }
            public string LocalFile { get; }
            public string RemoteFile { get; }
        }

        private sealed class DownloadJob
        {
            public DownloadJob(string remoteFile, string localFile)
            {
                RemoteFile = remoteFile;
                LocalFile = localFile;
            }
            public string RemoteFile { get; }
            public string LocalFile { get; }
        }

        private static string CombineRemote(string remoteRoot, string name)
        {
            var root = FtpConnection.NormalizeRemotePath(remoteRoot);
            var file = (name ?? "").Trim().Replace('\\', '/').Trim('/');
            if (string.IsNullOrWhiteSpace(file)) return root;
            return root == "/" ? "/" + file : root + "/" + file;
        }

        private static void Execute(FtpProfile ftp, Action<FtpClient> work)
        {
            if (ftp == null) throw new ArgumentNullException(nameof(ftp));
            Validate(ftp);
            using (var client = CreateClient(ftp))
            {
                client.Connect();
                try { work(client); }
                finally
                {
                    if (client.IsConnected) client.Disconnect();
                }
            }
        }

        private static void Validate(FtpProfile ftp)
        {
            if (string.IsNullOrWhiteSpace(ftp.Host))
                throw new InvalidOperationException("FTP Host non configurato.");
            if (string.IsNullOrWhiteSpace(ftp.Username))
                throw new InvalidOperationException("FTP Username non configurato.");
        }

        private static FtpClient CreateClient(FtpProfile ftp)
        {
            return FtpUploadService.CreateClient(ftp);
        }
    }
}
