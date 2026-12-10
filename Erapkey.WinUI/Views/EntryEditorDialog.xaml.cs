using Erapkey.WinUI.Helpers;
using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.ComponentModel;

namespace Erapkey.WinUI.Views;

/// <summary>
/// Adds or edits an entry: the form of <see cref="PasswordsViewModel.Draft"/>. Save keeps the dialog open when
/// saving fails (an invalid TOTP secret, a vault error); Cancel, the close button and Esc drop the draft.
/// </summary>
public sealed partial class EntryEditorDialog : ContentDialog
{
    private bool _saving;

    public EntryEditorDialog(PasswordsViewModel viewModel)
    {
        ViewModel = viewModel;
        InitializeComponent();
        TitleText.Text = L.Get(viewModel.IsAdding ? "AddEntryTitle" : "EditEntryTitle");

        UpdateSaveButton();
        viewModel.SaveEditCommand.CanExecuteChanged += SaveEdit_CanExecuteChanged;
        viewModel.PropertyChanged += ViewModel_PropertyChanged;
        PrimaryButtonClick += OnPrimaryButtonClick;
        // A new or edited entry starts with its name, as in the WPF card.
        Opened += (_, _) => NameBox.Focus(FocusState.Programmatic);
        Closed += (_, _) =>
        {
            viewModel.SaveEditCommand.CanExecuteChanged -= SaveEdit_CanExecuteChanged;
            viewModel.PropertyChanged -= ViewModel_PropertyChanged;
        };
    }

    public PasswordsViewModel ViewModel { get; }

    private void SaveEdit_CanExecuteChanged(object? sender, EventArgs e) => UpdateSaveButton();

    // Saving needs a name, as in the WPF editor.
    private void UpdateSaveButton() => IsPrimaryButtonEnabled = ViewModel.SaveEditCommand.CanExecute(null);

    private async void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        var deferral = args.GetDeferral();
        _saving = true;
        try
        {
            await ViewModel.SaveEditCommand.ExecuteAsync(null);
        }
        finally
        {
            _saving = false;
            // A draft that is still there was not saved: the dialog stays open and shows why.
            args.Cancel = ViewModel.IsEditing;
            deferral.Complete();
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The draft was dropped elsewhere: the list was reloaded after a sync, or the filter changed.
        if (e.PropertyName == nameof(PasswordsViewModel.IsEditing) && !ViewModel.IsEditing && !_saving)
            Hide();
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e) => Hide();
}
