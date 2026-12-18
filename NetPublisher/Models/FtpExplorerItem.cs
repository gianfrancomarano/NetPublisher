using System;

namespace NetPublisher.Models
{
    public sealed class FtpExplorerItem
    {
        public const string ParentEntryName = "..";
        public string Name { get; set; } = "";
        public string FullPath { get; set; } = "/";
        public bool IsDirectory { get; set; }
        /// <summary>Riga «..» per tornare alla cartella superiore.</summary>
        public bool IsParentEntry { get; set; }
        public long Size { get; set; }
        public DateTime? Modified { get; set; }
        public string Permissions { get; set; } = "";
        public string TypeLabel
        {
            get
            {
                if (IsParentEntry) return "Cartella superiore";
                return IsDirectory ? "Cartella" : "File";
            }
        }
        public string SizeLabel => IsDirectory ? "" : FormatSize(Size);

        private static string FormatSize(long size)
        {
            if (size < 1024) return size + " B";
            var kb = size / 1024d;
            if (kb < 1024) return kb.ToString("0.0") + " KB";
            var mb = kb / 1024d;
            if (mb < 1024) return mb.ToString("0.0") + " MB";
            var gb = mb / 1024d;
            return gb.ToString("0.00") + " GB";
        }
    }
}
