namespace NetPublisher.Models
{
    /// <summary>
    /// Larghezza persistita di una colonna di una griglia dati (tabella Preferences in NetPublisher.db).
    /// Consente di ripristinare il ridimensionamento delle colonne tra le sessioni.
    /// </summary>
    public sealed class GridColumnLayout
    {
        /// <summary>Identificatore stabile dello schema di colonne (es. "FtpExplorer.gridItems").</summary>
        public string Grid { get; set; } = "";
        /// <summary>Intestazione della colonna, usata come chiave stabile (es. "Nome").</summary>
        public string Column { get; set; } = "";
        /// <summary>Unità di misura WPF: Pixel, Star, Auto, SizeToHeader, SizeToCells.</summary>
        public string Unit { get; set; } = "Pixel";
        /// <summary>Valore della larghezza: peso per le colonne Star, altrimenti pixel.</summary>
        public double Value { get; set; }
        /// <summary>Larghezza effettiva in pixel (per le unità non assolute).</summary>
        public double DisplayValue { get; set; }

        public GridColumnLayout Copy()
        {
            return new GridColumnLayout
            {
                Grid = Grid ?? "",
                Column = Column ?? "",
                Unit = Unit ?? "Pixel",
                Value = Value,
                DisplayValue = DisplayValue
            };
        }
    }
}
