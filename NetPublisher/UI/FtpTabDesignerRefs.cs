using System.Windows.Controls;

namespace NetPublisher.UI
{
    public sealed class FtpTabDesignerRefs
    {
        public TabItem Tab { get; set; }
        public CheckBox Enabled { get; set; }
        public ComboBox Connection { get; set; }
        public Button RefreshConnection { get; set; }
        public Button SaveConnection { get; set; }
        public Button DeleteConnection { get; set; }
        public TextBox Host { get; set; }
        public TextBox Port { get; set; }
        public TextBox Username { get; set; }
        public TextBox Password { get; set; }
        public ComboBox RemotePath { get; set; }
        public Button BrowseRemote { get; set; }
        public CheckBox UseSsl { get; set; }
        public CheckBox UsePassive { get; set; }
        public CheckBox OnlyChanged { get; set; }
        public CheckBox CleanHosting { get; set; }
        public TextBox ZipFileName { get; set; }
        public TextBox Exclude { get; set; }
        public Button Transfer { get; set; }
    }
}
