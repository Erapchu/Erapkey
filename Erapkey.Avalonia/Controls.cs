using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Shapes;
using Path = Avalonia.Controls.Shapes.Path;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Erapkey.Core.Localization;

namespace Erapkey.AvaloniaClient;

/// <summary>A string of the shared Erapkey.Language resources, the same ones the WPF app shows.</summary>
public sealed class TrExtension(string key) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => LocalizationManager.Instance[key];
}

/// <summary>
/// Outline icons drawn in a 20×20 box. Plain geometry, so they render on every platform;
/// the Windows step can swap them for Segoe Fluent Icons like the WPF app.
/// </summary>
public static class Icons
{
    public static Geometry All { get; } = Parse("M7,5 H17 M7,10 H17 M7,15 H17 M3,5 H3.01 M3,10 H3.01 M3,15 H3.01");
    public static Geometry Key { get; } = Parse("M3,10 A3.5,3.5 0 1 0 10,10 A3.5,3.5 0 1 0 3,10 Z M10,10 H18 M15,10 V13 M18,10 V12.5");
    public static Geometry Terminal { get; } = Parse("M2.5,4 H17.5 V16 H2.5 Z M5.5,8 L8.5,10.5 L5.5,13 M10.5,13 H14.5");
    public static Geometry Card { get; } = Parse("M2.5,5 H17.5 V15 H2.5 Z M2.5,8.5 H17.5 M5.5,12.5 H9");
    public static Geometry Host { get; } = Parse("M3,3.5 H17 V8.5 H3 Z M3,11.5 H17 V16.5 H3 Z M6,6 H6.01 M6,14 H6.01");
    public static Geometry Folder { get; } = Parse("M2.5,5 V15.5 H17.5 V7 H9.5 L8,5 Z");
    public static Geometry Globe { get; } = Parse("M1.5,10 A8.5,8.5 0 1 0 18.5,10 A8.5,8.5 0 1 0 1.5,10 Z M10,1.5 C6.5,5.5 6.5,14.5 10,18.5 M10,1.5 C13.5,5.5 13.5,14.5 10,18.5 M1.5,10 H18.5");
    public static Geometry Lock { get; } = Parse("M5,9 H15 V17 H5 Z M7,9 V6.5 A3,3 0 0 1 13,6.5 V9");
    public static Geometry Plus { get; } = Parse("M10,4 V16 M4,10 H16");
    public static Geometry Edit { get; } = Parse("M4,16 L4.8,12.6 L13,4.4 L15.6,7 L7.4,15.2 Z M11.5,5.9 L14.1,8.5");
    public static Geometry Copy { get; } = Parse("M7,7 H16 V17 H7 Z M4,13 V3 H13");
    public static Geometry Eye { get; } = Parse("M2,10 C4.5,5.5 15.5,5.5 18,10 C15.5,14.5 4.5,14.5 2,10 Z M7.8,10 A2.2,2.2 0 1 0 12.2,10 A2.2,2.2 0 1 0 7.8,10 Z");

    private static Geometry Parse(string data) => StreamGeometry.Parse(data);
}

/// <summary>An outline icon in the text colour of its parent, 16 px by default.</summary>
public sealed class Icon : Viewbox
{
    public static readonly StyledProperty<Geometry?> DataProperty = AvaloniaProperty.Register<Icon, Geometry?>(nameof(Data));

    private readonly Path _path = new()
    {
        Width = 20, Height = 20, StrokeThickness = 1.5,
        StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
    };

    public Icon()
    {
        Width = Height = 16;
        Child = _path;
        _path.Bind(Shape.StrokeProperty, this.GetObservable(TextElement.ForegroundProperty));
    }

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == DataProperty) _path.Data = Data;
    }
}
