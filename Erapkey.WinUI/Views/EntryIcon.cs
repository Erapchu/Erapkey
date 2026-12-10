using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using System.ComponentModel;

namespace Erapkey.WinUI.Views;

/// <summary>
/// Icon of an entry: the site's favicon for logins once it is loaded, otherwise the glyph of its type;
/// the badge of the payment network for cards.
/// </summary>
public sealed partial class EntryIcon : ContentControl
{
    public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
        nameof(Data), typeof(EntryData), typeof(EntryIcon), new PropertyMetadata(null, (d, e) => ((EntryIcon)d).OnDataChanged((EntryData?)e.OldValue, (EntryData?)e.NewValue)));

    public static readonly DependencyProperty IconSizeProperty = DependencyProperty.Register(
        nameof(IconSize), typeof(double), typeof(EntryIcon), new PropertyMetadata(18.0, (d, _) => ((EntryIcon)d).Update()));

    public EntryIcon()
    {
        IsTabStop = false;
        HorizontalContentAlignment = HorizontalAlignment.Center;
        VerticalContentAlignment = VerticalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        // The data outlives a recycled list row, so the row stops listening when it leaves the tree.
        Loaded += (_, _) => Listen(Data, true);
        Unloaded += (_, _) => Listen(Data, false);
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

    private void OnDataChanged(EntryData? oldData, EntryData? newData)
    {
        Listen(oldData, false);
        if (IsLoaded)
            Listen(newData, true);
        Update();
    }

    private void Listen(EntryData? data, bool listen)
    {
        if (data is null)
            return;
        data.PropertyChanged -= Data_PropertyChanged;
        if (listen)
            data.PropertyChanged += Data_PropertyChanged;
    }

    private void Data_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EntryData.Image) or nameof(EntryData.Glyph) or nameof(CardEntry.Brand))
            Update();
    }

    private void Update()
    {
        Content = Data switch
        {
            null => null,
            { Image: { } image } => new Image { Source = image, Width = IconSize, Height = IconSize },
            CardEntry card => CardIcon(card),
            var data => new FontIcon { Glyph = data.Glyph, FontSize = IconSize }
        };
    }

    /// <summary>The network's badge, 32x20 in the list as in the WPF client, scaled up in the details card.</summary>
    private CardBrandIcon CardIcon(CardEntry card)
    {
        var icon = new CardBrandIcon
        {
            Brand = card.Brand,
            Width = Math.Round(IconSize * 16 / 9),
            Height = Math.Round(IconSize * 10 / 9)
        };
        ToolTipService.SetToolTip(icon, card.BrandName);
        AutomationProperties.SetName(icon, card.BrandName);
        return icon;
    }
}
