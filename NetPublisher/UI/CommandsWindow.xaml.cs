using System;
using System.Windows;
using NetPublisher.Models;
using NetPublisher.Services;

namespace NetPublisher.UI
{
    public partial class CommandsWindow : Window
    {
        private readonly PreferencesStore _store;
        private AppPreferences _working;

        public AppPreferences SavedPreferences { get; private set; }

        public CommandsWindow(PreferencesStore store)
        {
            InitializeComponent();
            _store = store ?? throw new ArgumentNullException(nameof(store));
            _working = PreferencesStore.Normalize((_store.Current ?? AppPreferences.CreateDefault()).Clone());
            LoadUiFrom(_working);
        }

        private void LoadUiFrom(AppPreferences prefs)
        {
            txtGitScriptInit.Text = NormalizeScriptDisplay(prefs.GitScriptInit);
            txtGitScriptUpdate.Text = NormalizeScriptDisplay(prefs.GitScriptUpdate);
            txtGitScriptStatus.Text = NormalizeScriptDisplay(prefs.GitScriptStatus);
            txtGitScriptTransfer.Text = NormalizeScriptDisplay(prefs.GitScriptTransfer);
        }

        private AppPreferences ReadUi()
        {
            var prefs = PreferencesStore.Normalize((_store.Current ?? AppPreferences.CreateDefault()).Clone());
            prefs.GitScriptInit = (txtGitScriptInit.Text ?? "").Trim();
            prefs.GitScriptUpdate = (txtGitScriptUpdate.Text ?? "").Trim();
            prefs.GitScriptStatus = (txtGitScriptStatus.Text ?? "").Trim();
            prefs.GitScriptTransfer = (txtGitScriptTransfer.Text ?? "").Trim();
            return PreferencesStore.Normalize(prefs);
        }

        private static string NormalizeScriptDisplay(string script)
        {
            if (string.IsNullOrEmpty(script)) return "";
            return script.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", Environment.NewLine);
        }

        private void btnResetCommands_Click(object sender, RoutedEventArgs e)
        {
            _working = PreferencesStore.Normalize((_store.Current ?? AppPreferences.CreateDefault()).Clone());
            _working.ResetCommandsToDefaults();
            LoadUiFrom(_working);
        }

        private void btnCancel_Click(object sender, RoutedEventArgs e)
        {
            DialogResult = false;
            Close();
        }

        private void btnSave_Click(object sender, RoutedEventArgs e)
        {
            var prefs = ReadUi();
            _store.Save(prefs);
            SavedPreferences = prefs;
            DialogResult = true;
            Close();
        }
    }
}
