using Erapkey.Core.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Erapkey.WinUI.Views;

/// <summary>Badge of a payment network; a generic card for <see cref="CardBrand.Unknown"/> and <see cref="CardBrand.Other"/>.</summary>
public sealed partial class CardBrandIcon : UserControl
{
    public static readonly DependencyProperty BrandProperty = DependencyProperty.Register(
        nameof(Brand), typeof(CardBrand), typeof(CardBrandIcon),
        new PropertyMetadata(CardBrand.Unknown, (d, _) => ((CardBrandIcon)d).ShowBrand()));

    public CardBrandIcon()
    {
        InitializeComponent();
        ShowBrand();
    }

    public CardBrand Brand
    {
        get => (CardBrand)GetValue(BrandProperty);
        set => SetValue(BrandProperty, value);
    }

    private void ShowBrand()
    {
        if (Badges is null)
            return;

        UIElement shown = Brand switch
        {
            CardBrand.Visa => Visa,
            CardBrand.Mastercard => Mastercard,
            CardBrand.Maestro => Maestro,
            CardBrand.Mir => Mir,
            CardBrand.AmericanExpress => AmericanExpress,
            CardBrand.UnionPay => UnionPay,
            CardBrand.Jcb => Jcb,
            CardBrand.Discover => Discover,
            _ => Generic,
        };
        // Not Generic.Parent, as in WPF: WinUI sets Parent only once the control is in the tree.
        foreach (var child in Badges.Children)
            child.Visibility = ReferenceEquals(child, shown) ? Visibility.Visible : Visibility.Collapsed;
    }
}
