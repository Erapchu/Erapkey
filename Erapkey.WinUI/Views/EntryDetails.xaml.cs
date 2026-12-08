using Erapkey.WinUI.Helpers;
using Erapkey.WinUI.ViewModels;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using System.Numerics;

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
        switch (e.PropertyName)
        {
            case nameof(PasswordsViewModel.IsEditing):
                // A new or edited entry starts with its name, as in the WPF card.
                if (ViewModel.IsEditing)
                    DispatcherQueue.TryEnqueue(() => NameEditBox.Focus(FocusState.Programmatic));
                PlayEntrance();
                break;
            case nameof(PasswordsViewModel.Selected):
                PlayEntrance();
                break;
        }
    }

    private bool _entranceQueued;

    /// <summary>
    /// The card slides in from the right and fades in when it shows another entry or switches between viewing and
    /// editing. A save changes both at once, so they are played as one.
    /// </summary>
    private void PlayEntrance()
    {
        if (_entranceQueued || !App.Current.Settings.AnimationsEnabled)
            return;
        _entranceQueued = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _entranceQueued = false;
            if (!ViewModel.HasDetails)
                return;

            var visual = ElementCompositionPreview.GetElementVisual(Card);
            var compositor = visual.Compositor;
            ElementCompositionPreview.SetIsTranslationEnabled(Card, true);
            // The Fluent "decelerate" curve: fast at first, settling into place.
            var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(0.1f, 0.9f), new Vector2(0.2f, 1f));
            var duration = TimeSpan.FromMilliseconds(250);

            var slide = compositor.CreateVector3KeyFrameAnimation();
            slide.InsertKeyFrame(0, new Vector3(EntranceOffset, 0, 0));
            slide.InsertKeyFrame(1, Vector3.Zero, ease);
            slide.Duration = duration;

            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0, 0);
            fade.InsertKeyFrame(1, 1, ease);
            fade.Duration = duration;

            visual.StartAnimation("Translation", slide);
            visual.StartAnimation(nameof(Visual.Opacity), fade);
        });
    }

    private const float EntranceOffset = 32;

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
