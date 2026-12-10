using Microsoft.Win32;
using Erapkey.Core.Localization;
using Erapkey.Core.Services;
using Erapkey.Desktop.ViewModels.Entries;
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Erapkey.Desktop.Views.Controls.Entries
{
    public partial class SshKeyEditor : UserControl
    {
        public SshKeyEditor()
        {
            InitializeComponent();
        }

        private SshKeyViewModel Draft => DataContext as SshKeyViewModel;

        private void Editor_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e) => ShowStatus(null);

        private void ShowStatus(string resourceKey) =>
            SshKeyStatus.Text = resourceKey == null ? string.Empty : LocalizationManager.Instance[resourceKey];

        private void ImportSshKey_Click(object sender, RoutedEventArgs e)
        {
            if (Draft is not { } draft)
                return;

            var dialog = new OpenFileDialog { Filter = SshKeyFiles.Filter, InitialDirectory = SshKeyFiles.SshDirectory };
            if (dialog.ShowDialog(Window.GetWindow(this)) != true || !ReferenceEquals(Draft, draft))
                return;

            try
            {
                if (!Erapkey.Core.Services.SshKeyFiles.TryReadKeyPair(dialog.FileName, out var privateKey, out var publicKey, out var name))
                {
                    ShowStatus("InvalidSshKeyFile");
                    return;
                }

                // The public key goes last: setting the private key may replace it with one without a comment.
                if (privateKey != null)
                    draft.PrivateKey = privateKey;
                if (publicKey != null)
                    draft.PublicKey = publicKey;
                if (EntryHost.FindCard(this)?.DisplayedDraft is { NameFieldVM.HasText: false } entry)
                    entry.NameFieldVM.Value = name;
                ShowStatus(null);
            }
            catch (InvalidDataException)
            {
                ShowStatus("SshKeyFileTooLarge");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ShowStatus("InvalidSshKeyFile");
            }
        }

        private void GenerateSshKey_Click(object sender, RoutedEventArgs e)
        {
            if (Draft is not { HasPrivateKey: false } draft)
                return;

            // Same default comment as ssh-keygen.
            var (privateKey, publicKey) = SshKeys.GenerateEd25519($"{Environment.UserName}@{Environment.MachineName}");
            draft.PrivateKey = privateKey;
            draft.PublicKey = publicKey;
            draft.Passphrase = null;
            ShowStatus(null);
        }
    }
}
