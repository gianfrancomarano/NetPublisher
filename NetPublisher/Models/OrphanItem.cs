using System.Collections.Generic;
using System.ComponentModel;

namespace NetPublisher.Models
{
    public static class OrphanCleanupMode
    {
        public const string Completo = "Completo";
        public const string Compresso = "Compresso";
        public const string Git = "Git";
    }

    public sealed class OrphanScanResult
    {
        public string Mode { get; set; } = "";
        public string Criterio { get; set; } = "";
        public string Destinazione { get; set; } = "";
        public int Attesi { get; set; }
        public List<OrphanItem> Items { get; set; } = new List<OrphanItem>();
    }

    public sealed class OrphanItem : INotifyPropertyChanged
    {
        private bool _selezionato = true;
        public event PropertyChangedEventHandler PropertyChanged;
        public bool Selezionato
        {
            get { return _selezionato; }
            set
            {
                if (_selezionato == value) return;
                _selezionato = value;
                var h = PropertyChanged;
                if (h != null) h(this, new PropertyChangedEventArgs("Selezionato"));
            }
        }
        public string Percorso { get; set; } = "";
        public string Nome { get; set; } = "";
        public bool IsDirectory { get; set; }
        public long Dimensione { get; set; }
        public string Motivo { get; set; } = "";
        public long GitReleaseId { get; set; }
        public string GitTagName { get; set; } = "";
        public string TipoLabel
        {
            get
            {
                if (GitReleaseId > 0) return "Release";
                return IsDirectory ? "Cartella" : "File";
            }
        }
        public string DimensioneLabel
        {
            get
            {
                if (IsDirectory) return "";
                if (Dimensione < 1024) return Dimensione + " B";
                var kb = Dimensione / 1024.0;
                if (kb < 1024) return kb.ToString("0.#") + " KB";
                return (kb / 1024.0).ToString("0.#") + " MB";
            }
        }
    }
}
