using Erapkey.WinUI.Helpers;
using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Erapkey.WinUI.Views;

public sealed partial class EntryDetails : UserControl
{
    public EntryDetails() => InitializeComponent();

    public static readonly DependencyProperty ViewModelProperty = DependencyProperty.Register(
        nameof(ViewModel), typeof(PasswordsViewModel), typeof(EntryDetails), new PropertyMetadata(null));

    public PasswordsViewModel ViewModel
    {
        get => (PasswordsViewModel)GetValue(ViewModelProperty);
        set => SetValue(ViewModelProperty, value);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.Selected is { } entry)
            DeleteConfirmation.Show((FrameworkElement)sender, entry, ViewModel);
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
