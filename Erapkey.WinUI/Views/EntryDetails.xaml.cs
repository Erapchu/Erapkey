using Erapkey.WinUI.Helpers;
using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Erapkey.WinUI.Views;

public sealed partial class EntryDetails : UserControl
{
    public EntryDetails() => InitializeComponent();

    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(PasswordsViewModel), typeof(EntryDetails), new PropertyMetadata(null, OnViewModelChanged));

    public PasswordsViewModel ViewModel
    {
        get => (PasswordsViewModel)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    private static void OnViewModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var details = (EntryDetails)d;
        if (e.OldValue is PasswordsViewModel old)
            old.PropertyChanged -= details.ViewModel_PropertyChanged;
        if (e.NewValue is PasswordsViewModel model)
            model.PropertyChanged += details.ViewModel_PropertyChanged;
    }

    private void ViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // A new or edited entry starts with its name, as in the WPF card.
        if (e.PropertyName == nameof(PasswordsViewModel.IsEditing) && ViewModel.IsEditing)
            DispatcherQueue.TryEnqueue(() => NameEditBox.Focus(FocusState.Programmatic));
    }

    public static string CardNumber(string formatted, string masked, bool revealed) => revealed ? formatted : masked;

    public static string Modified(DateTime utc) => L.Format("ModifiedFormatted", utc.ToLocalTime());

    public static string Created(DateTime utc) => L.Format("CreatedFormatted", utc.ToLocalTime());

    /// <summary>A linked SSH key whose entry is gone shows in the caution colour.</summary>
    public static Microsoft.UI.Xaml.Media.Brush MissingKeyBrush(bool missing) =>
        (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[missing ? "SystemFillColorCautionBrush" : "TextFillColorPrimaryBrush"];
}

/// <summary>Picks the view or editor of an entry type, as the WPF DataTemplates keyed by type did.</summary>
public sealed partial class EntryTemplateSelector : DataTemplateSelector
{
    public DataTemplate? Login { get; set; }
    public DataTemplate? Card { get; set; }
    public DataTemplate? Host { get; set; }
    public DataTemplate? SshKey { get; set; }

    protected override DataTemplate? SelectTemplateCore(object item) => item switch
    {
        LoginEntry => Login,
        CardEntry => Card,
        HostEntry => Host,
        SshKeyEntry => SshKey,
        _ => null
    };

    protected override DataTemplate? SelectTemplateCore(object item, DependencyObject container) => SelectTemplateCore(item);
}
