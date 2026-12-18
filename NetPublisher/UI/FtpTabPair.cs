using System;
using System.Windows;
using System.Windows.Controls;
using NetPublisher.Models;
using NetPublisher.Services;

namespace NetPublisher.UI
{
    public sealed class FtpTabPair
    {
        public FtpTabControls Full { get; private set; }
        public FtpTabControls Zip { get; private set; }

        public void CreateIfNeeded(FtpTabDesignerRefs fullRefs, FtpTabDesignerRefs zipRefs)
        {
            if (Full == null)
                Full = FtpTabControls.FromDesigner(FtpTransferMode.Full, "Completo", fullRefs);
            if (Zip == null)
                Zip = FtpTabControls.FromDesigner(FtpTransferMode.Zip, "Compresso", zipRefs);
        }

        public void Initialize(
            ConnectionStore connections,
            Action markDirty,
            Action onEnabledOrHostChanged,
            Action onRemotePathChanged,
            Func<bool> isLoadingUi)
        {
            if (Full == null || Zip == null) return;
            Full.AttachConnectionStore(connections);
            Zip.AttachConnectionStore(connections);
            Full.WireDirty(markDirty);
            Zip.WireDirty(markDirty);
            if (Full.Enabled != null)
                Full.Enabled.Click += (s, e) => onEnabledOrHostChanged?.Invoke();
            if (Zip.Enabled != null)
                Zip.Enabled.Click += (s, e) => onEnabledOrHostChanged?.Invoke();
            WireRemotePath(Full.RemotePath, onRemotePathChanged, isLoadingUi);
            WireRemotePath(Zip.RemotePath, onRemotePathChanged, isLoadingUi);
        }

        private static void WireRemotePath(ComboBox remote, Action handler, Func<bool> isLoadingUi)
        {
            if (remote == null || handler == null) return;
            remote.SelectionChanged += (s, e) =>
            {
                if (isLoadingUi != null && isLoadingUi()) return;
                handler();
            };
            remote.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent,
                new TextChangedEventHandler((s, e) =>
                {
                    if (isLoadingUi != null && isLoadingUi()) return;
                    handler();
                }));
        }

        public void LoadFrom(SolutionProfile profile)
        {
            if (profile == null) return;
            Full?.LoadFrom(profile.Ftp);
            Zip?.LoadFrom(profile.FtpZip);
        }

        public void SaveTo(SolutionProfile profile)
        {
            if (profile == null) return;
            if (profile.Ftp == null) profile.Ftp = new FtpConfig { TransferMode = FtpTransferMode.Full };
            if (profile.FtpZip == null) profile.FtpZip = new FtpConfig { TransferMode = FtpTransferMode.Zip };
            Full?.SaveTo(profile.Ftp);
            Zip?.SaveTo(profile.FtpZip);
        }

        public void Clear()
        {
            Full?.Clear();
            Zip?.Clear();
        }

        public void RestyleIconButtons()
        {
            Full?.RestyleIconButtons();
            Zip?.RestyleIconButtons();
        }

        public void ApplyTransferButtonThemes()
        {
            // Stile Theme.AccentButton dichiarato in MainWindow.xaml.
        }

        public void ApplyTransferGlyphs()
        {
            if (Full?.Transfer != null)
                GlyphButtonHelper.Set(Full.Transfer, "\uE898", "Distribuisci Completo");
            if (Zip?.Transfer != null)
                GlyphButtonHelper.Set(Zip.Transfer, "\uE8B7", "Distribuisci Compresso");
        }

        public void ReloadAllConnections()
        {
            Full?.ReloadConnectionListFromStore();
            Zip?.ReloadConnectionListFromStore();
        }

        public void SetTransfersEnabled(bool enabled)
        {
            if (Full?.Transfer != null)
                Full.Transfer.IsEnabled = enabled;
            if (Zip?.Transfer != null)
                Zip.Transfer.IsEnabled = enabled;
        }
    }
}
