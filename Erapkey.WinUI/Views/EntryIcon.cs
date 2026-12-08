using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Erapkey.WinUI.Views;

/// <summary>
/// Icon of an entry: the glyph of its type, the default site icon for logins and a badge with the
/// payment network for cards. The WPF client shows favicons and drawn card logos instead.
/// </summary>
public sealed partial class EntryIcon : ContentControl
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data), typeof(EntryData), typeof(EntryIcon), new PropertyMetadata(null, (d, _) => ((EntryIcon)d).Update()));

    public static readonly DependencyProperty IconSizeProperty = DependencyProperty.Register(
        nameof(IconSize), typeof(double), typeof(EntryIcon), new PropertyMetadata(18.0, (d, _) => ((EntryIcon)d).Update()));

    public EntryIcon()
    {
        IsTabStop = false;
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
    }

    public EntryData? Data
    {
        get => (EntryData?)GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public double IconSize
    {
        get => (double)GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    private void Update()
    {
        Content = Data switch
        {
            null => null,
            CardEntry card => new Border
            {
                Width = Math.Round(IconSize * 1.6),
                Height = Math.Round(IconSize * 1.0),
                Style = (Style)Application.Current.Resources["CardBadgeStyle"],
                Child = new TextBlock
                {
                    Text = card.BrandShort,
                    FontSize = Math.Max(8, IconSize * 0.42),
                    FontWeight = FontWeights.Bold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            },
            var data => new FontIcon { Glyph = data.Glyph, FontSize = IconSize }
        };
    }
}
