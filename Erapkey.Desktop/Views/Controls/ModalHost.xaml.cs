using Erapkey.Core.Models;
using Erapkey.Desktop.Controls;
using Erapkey.Desktop.Helpers;
using Erapkey.Desktop.ViewModels;
using Erapkey.Desktop.ViewModels.Dialogs;
using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Erapkey.Desktop.Views.Controls
{
    public partial class ModalHost : UserControl
    {
        private const double WindowInset = 8;
        private const double BackdropOpacity = 0.32;
        private const double ShadowOpacity = 0.36;
        private const double CenteredCardRestScale = 1.05;
        private static readonly TimeSpan OpenDuration = TimeSpan.FromMilliseconds(180);
        private static readonly TimeSpan ResizeDuration = TimeSpan.FromMilliseconds(210);
        private static readonly TimeSpan CloseDuration = TimeSpan.FromMilliseconds(180);

        private const double DialogMaxWidth = 400;
        private const double EditorMaxWidth = 560;

        /// <summary>
        /// One modal shown by the host: either the credential editor
        /// or a dialog card (<see cref="Dialog"/> is set). Both are centered in the window.
        /// </summary>
        /// <param name="Source">Element that receives focus back when the modal closes.</param>
        private sealed record ModalSession(FrameworkElement Source)
        {
            // Credential editor
            public CredentialsDetailsControl Card { get; init; }
            public CredentialsDetailsControl Details { get; init; }
            public PasswordsViewModel ViewModel { get; init; }

            // Dialog
            public FrameworkElement Dialog { get; init; }
            /// <summary>Limits the dialog width to the width of this element, when set.</summary>
            public FrameworkElement WidthLimit { get; init; }
            /// <summary>Invoked on Escape. Closes the dialog when not set.</summary>
            public Action Cancel { get; init; }
            /// <summary>Invoked once the dialog has been removed from the host.</summary>
            public Action Released { get; init; }

            public bool IsDialog => Dialog != null;
        }

        private ModalSession _session;
        private Rect _layout;
        private bool _closing;
        private bool _waitingForDraft;
        // The editor card is hidden until its layout has settled; see RevealEditorCard.
        private bool _revealPending;
        private TaskCompletionSource _released = NewReleasedSignal();

        public ModalHost()
        {
            InitializeComponent();
        }

        private static TaskCompletionSource NewReleasedSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        /// Whether a dialog can be shown now: nothing is open, or the open modal is already closing
        /// (the dialog then waits for it to finish).
        /// </summary>
        internal bool CanOpen => _session == null || _closing;

        /// <summary>
        /// Shows a dialog card centered in the window.
        /// </summary>
        /// <param name="dialog">The card. It must be a <see cref="FrameworkElement"/>.</param>
        /// <param name="focusReturn">Element focused after the dialog closes; defaults to the currently focused element.</param>
        /// <returns>A task that completes when the dialog raises <see cref="IModalDialog.CloseRequested"/>
        /// or is dismissed by the host; immediately if another modal is open.</returns>
        internal async Task ShowDialogAsync(IModalDialog dialog, FrameworkElement focusReturn = null)
        {
            var element = (FrameworkElement)dialog;
            if (focusReturn == null && Keyboard.FocusedElement is FrameworkElement focused &&
                !IsAncestorOf(focused) && Window.GetWindow(focused) == Window.GetWindow(this))
                focusReturn = focused;
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            void Finish()
            {
                completion.TrySetResult();
                if (ReferenceEquals(_session?.Dialog, element))
                    Close();
            }

            // Subscribe first: the dialog may finish while it waits for a closing modal.
            dialog.CloseRequested += Finish;
            try
            {
                while (_session != null)
                {
                    if (!_closing)
                        return;
                    await _released.Task;
                }

                if (completion.Task.IsCompleted)
                    return;

                var session = new ModalSession(focusReturn)
                {
                    Dialog = element,
                    Cancel = dialog.Cancel,
                    Released = () => completion.TrySetResult()
                };
                OpenDialog(session, dialog.InitialFocus);
                await completion.Task;
            }
            finally
            {
                dialog.CloseRequested -= Finish;
            }
        }

        /// <summary>
        /// Shows a message dialog centered in the window.
        /// </summary>
        /// <param name="viewModel">Dialog content and buttons.</param>
        /// <param name="focusReturn">Element focused after the dialog closes.</param>
        /// <returns>The chosen button, or <see cref="DialogChoice.None"/> if the dialog was dismissed
        /// or another modal is already open.</returns>
        internal async Task<DialogChoice> ShowMessageAsync(MessageDialogViewModel viewModel, FrameworkElement focusReturn = null)
        {
            var card = new MessageDialogCard { DataContext = viewModel };
            await ShowDialogAsync(card, focusReturn);
            return card.Result ?? DialogChoice.None;
        }

        internal void OpenForEdit(CredentialsDetailsControl details, Button source, PasswordsViewModel viewModel)
        {
            if (_session != null)
                return;

            var session = OpenEditor(new CredentialsDetailsControl(), details, source, viewModel);
            if (viewModel.EditCommand.CanExecute(null))
                viewModel.EditCommand.Execute(null);
            if (ReferenceEquals(_session, session) && _waitingForDraft)
                Close();
        }

        internal async Task OpenForAddAsync(CredentialsDetailsControl details, Button source, PasswordsViewModel viewModel,
            CredentialType type)
        {
            if (_session != null)
                return;

            var card = new CredentialsDetailsControl();
            card.UseDefaultIcon();
            var session = OpenEditor(card, details, source, viewModel);
            try
            {
                await viewModel.AddCommand.ExecuteAsync(type);
            }
            finally
            {
                if (ReferenceEquals(_session, session) && _waitingForDraft)
                    Close();
            }
        }

        internal void OpenForDelete(CredentialsDetailsControl details, Decorator anchor, Button source, PasswordsViewModel viewModel)
        {
            if (_session != null || viewModel.SelectedCredentialVM is not { } credential)
                return;

            var card = new CredentialDeleteConfirmation { DataContext = credential };
            var session = new ModalSession(source) { WidthLimit = anchor, Dialog = card };
            card.CancelButton.Click += (_, _) => Close();
            card.ConfirmButton.Click += async (_, _) => await ConfirmDeletionAsync(session, card, viewModel, credential);
            OpenDialog(session, card.CancelButton);
        }

        private async Task ConfirmDeletionAsync(ModalSession session, CredentialDeleteConfirmation card,
            PasswordsViewModel viewModel, CredentialViewModel credential)
        {
            if (!ReferenceEquals(_session, session) || _closing || !CardContent.IsEnabled)
                return;

            CardContent.IsEnabled = false;
            Focus();
            var deleted = await viewModel.DeleteCredentialAsync(credential);
            if (!ReferenceEquals(_session, session))
                return;

            if (deleted)
                Close();
            else
            {
                CardContent.IsEnabled = true;
                card.CancelButton.Focus();
            }
        }

        private void OpenDialog(ModalSession session, IInputElement initialFocus)
        {
            _session = session;
            ShowCard(session.Dialog, session);
            RevealCard(UiAnimations.ShouldAnimate(this));
            if (initialFocus == null)
                return;

            initialFocus.Focus();
            // A freshly added card may not accept focus until it has been laid out.
            Dispatcher.InvokeAsync(() =>
            {
                if (ReferenceEquals(_session, session) && !_closing && !CardContent.IsKeyboardFocusWithin)
                    initialFocus.Focus();
            }, DispatcherPriority.Loaded);
        }

        private ModalSession OpenEditor(CredentialsDetailsControl card, CredentialsDetailsControl details, Button source,
            PasswordsViewModel viewModel)
        {
            var session = new ModalSession(source) { Card = card, Details = details, ViewModel = viewModel };
            _session = session;
            _waitingForDraft = true;
            viewModel.PropertyChanged += DraftChanged;

            // The host controls when the form gets and releases its draft; the page behind keeps showing the entry.
            card.DisplayedDraft = null;
            card.DataContext = viewModel;
            details.DisplayedDraft = null;

            card.UseModalSurface();
            ShowCard(card, session);
            return session;
        }

        /// <summary>Places the card in the host, still hidden, and shows the backdrop.</summary>
        private void ShowCard(UIElement card, ModalSession session)
        {
            CardContent.Child = card;
            CardPanel.Opacity = 0;
            CardShadow.Opacity = ShadowOpacity;
            Visibility = Visibility.Visible;
            Focus();
            SetLayout(GetLayout(session));
            if (UiAnimations.ShouldAnimate(this))
                AnimateDouble(Backdrop, OpacityProperty, 0, BackdropOpacity, OpenDuration);
            else
                Backdrop.Opacity = BackdropOpacity;
        }

        private FrameworkElement Surface => (FrameworkElement)Parent;

        private Rect GetLayout(ModalSession session)
        {
            var width = Surface.ActualWidth - 2 * WindowInset;
            var height = Surface.ActualHeight - 2 * WindowInset;
            if (session.Dialog is { } dialog)
            {
                width = Math.Min(DialogMaxWidth, width);
                if (session.WidthLimit != null)
                    width = Math.Min(session.WidthLimit.ActualWidth, width);
                dialog.Measure(new Size(width, double.PositiveInfinity));
                height = Math.Min(height, dialog.DesiredSize.Height);
            }
            else
            {
                width = Math.Min(EditorMaxWidth, width);
                height = FitEditorHeight(session.Card, width, height);
            }

            return CenterCard(width, height);
        }

        private Rect CenterCard(double width, double height) =>
            new((Surface.ActualWidth - width) / 2, (Surface.ActualHeight - height) / 2, width, height);

        private static double FitEditorHeight(CredentialsDetailsControl card, double width, double availableHeight) =>
            card.IsEditing ? Math.Clamp(card.MeasureEditorHeight(width), 1, availableHeight) : availableHeight;

        private void SetLayout(Rect bounds)
        {
            _layout = bounds;
            Canvas.SetLeft(CardPanel, bounds.X);
            Canvas.SetTop(CardPanel, bounds.Y);
            CardPanel.Width = bounds.Width;
            CardPanel.Height = bounds.Height;
            ContentClip.Rect = new Rect(bounds.Size);
            CardShadow.ShadowBounds = new Rect(bounds.Size);
        }

        private Rect CurrentCardBounds =>
            new(new Point(_layout.X + CardOffset.X, _layout.Y + CardOffset.Y), ContentClip.Rect.Size);

        private void AnimateBounds(Rect from, Rect to, TimeSpan duration)
        {
            // Scale the card surface. The form moves and clips at its final layout size.
            AnimateDouble(CardOffset, TranslateTransform.XProperty, from.X - _layout.X, to.X - _layout.X, duration);
            AnimateDouble(CardOffset, TranslateTransform.YProperty, from.Y - _layout.Y, to.Y - _layout.Y, duration);
            AnimateDouble(SurfaceScale, ScaleTransform.ScaleXProperty, from.Width / _layout.Width, to.Width / _layout.Width, duration);
            AnimateDouble(SurfaceScale, ScaleTransform.ScaleYProperty, from.Height / _layout.Height, to.Height / _layout.Height, duration);

            var clip = new RectAnimation(new Rect(from.Size), new Rect(to.Size), duration) { EasingFunction = MoveEase() };
            ContentClip.BeginAnimation(RectangleGeometry.RectProperty, clip);
            CardShadow.BeginAnimation(PrerenderedShadow.ShadowBoundsProperty, clip);
        }

        private static CubicEase MoveEase() => new() { EasingMode = EasingMode.EaseInOut };

        private static void AnimateDouble(IAnimatable target, DependencyProperty property, double from, double to, TimeSpan duration) =>
            target.BeginAnimation(property, new DoubleAnimation(from, to, duration) { EasingFunction = MoveEase() });

        private void RevealCard(bool animate)
        {
            if (!animate)
            {
                CardPanel.Opacity = 1;
                return;
            }

            CenteredCardScale.ScaleX = CenteredCardRestScale;
            CenteredCardScale.ScaleY = CenteredCardRestScale;
            AnimateCard(1, 1, OpenDuration);
        }

        private void AnimateCard(double opacity, double scale, TimeSpan duration)
        {
            AnimateDouble(CardPanel, OpacityProperty, CardPanel.Opacity, opacity, duration);
            AnimateDouble(CenteredCardScale, ScaleTransform.ScaleXProperty, CenteredCardScale.ScaleX, scale, duration);
            AnimateDouble(CenteredCardScale, ScaleTransform.ScaleYProperty, CenteredCardScale.ScaleY, scale, duration);
        }

        private void DraftChanged(object sender, PropertyChangedEventArgs e)
        {
            if (_closing)
                return;

            if (e.PropertyName == nameof(PasswordsViewModel.DraftCredential))
            {
                if (_session.ViewModel.DraftCredential is { } draft)
                {
                    _session.Card.DisplayedDraft = draft;
                    if (_waitingForDraft)
                    {
                        _waitingForDraft = false;
                        RevealEditorCard(_session, UiAnimations.ShouldAnimate(this));
                    }
                    else
                        UpdateCardLayout(animate: false);
                }
                else if (!_waitingForDraft)
                    Close();
            }
        }

        /// <summary>
        /// Sizes and shows the still hidden editor card. The editor of the entry type comes from a
        /// DataTemplate created during the first layout, and WPF applies its bindings (which hide parts of
        /// the form) only after that pass. Measured at once, the card would open too tall and then shrink;
        /// so wait until layout has settled, which happens before work at Loaded priority.
        /// </summary>
        private void RevealEditorCard(ModalSession session, bool animate)
        {
            _revealPending = true;
            Dispatcher.InvokeAsync(() =>
            {
                if (!ReferenceEquals(_session, session) || _closing || !_revealPending)
                    return;

                _revealPending = false;
                UpdateCardLayout(animate: false);
                RevealCard(animate);
            }, DispatcherPriority.Loaded);
        }

        private void Close()
        {
            if (_session is not { } session || _closing)
                return;

            _closing = true;
            if (_waitingForDraft)
                session.ViewModel.AddCommand.Cancel();

            if (!UiAnimations.ShouldAnimate(this))
            {
                Release(restoreFocus: true);
                return;
            }

            CardContent.IsEnabled = false;
            Focus();
            AnimateCard(0, CenteredCardRestScale, CloseDuration);
            var fade = new DoubleAnimation(Backdrop.Opacity, 0, CloseDuration) { EasingFunction = MoveEase() };
            fade.Completed += (_, _) =>
            {
                if (ReferenceEquals(_session, session))
                    Release(restoreFocus: true);
            };
            Backdrop.BeginAnimation(OpacityProperty, fade);
        }

        internal void Dismiss()
        {
            if (_session is not { } session)
                return;

            Release(restoreFocus: false);
            if (!session.IsDialog && session.ViewModel.CancelEditCommand.CanExecute(null))
                session.ViewModel.CancelEditCommand.Execute(null);
        }

        private void Release(bool restoreFocus)
        {
            var session = _session;
            _session = null;
            if (session.ViewModel != null)
                session.ViewModel.PropertyChanged -= DraftChanged;
            if (_waitingForDraft)
                session.ViewModel.AddCommand.Cancel();

            _waitingForDraft = false;
            _revealPending = false;
            _closing = false;
            Visibility = Visibility.Collapsed;
            Backdrop.BeginAnimation(OpacityProperty, null);
            CardPanel.BeginAnimation(OpacityProperty, null);
            CenteredCardScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            CenteredCardScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            CardPanel.Opacity = 1;
            CenteredCardScale.ScaleX = 1;
            CenteredCardScale.ScaleY = 1;
            Backdrop.Opacity = 0;
            CardShadow.Opacity = 0;
            CardContent.IsEnabled = true;
            ResetBoundsAnimations();

            CardContent.Child = null;
            if (!session.IsDialog)
                ReleaseDraft(session);

            if (restoreFocus && session.Source is { } source)
                Dispatcher.InvokeAsync(() => source.Focus(), DispatcherPriority.Input);
            session.Released?.Invoke();
            var released = _released;
            _released = NewReleasedSignal();
            released.TrySetResult();
        }

        private static void ReleaseDraft(ModalSession session)
        {
            session.Card.DisplayedDraft = null;
            session.Card.ClearValue(DataContextProperty);
            session.Details.FollowDraft();
        }

        private void ResetBoundsAnimations()
        {
            CardOffset.BeginAnimation(TranslateTransform.XProperty, null);
            CardOffset.BeginAnimation(TranslateTransform.YProperty, null);
            SurfaceScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            SurfaceScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            ContentClip.BeginAnimation(RectangleGeometry.RectProperty, null);
            CardShadow.BeginAnimation(PrerenderedShadow.ShadowBoundsProperty, null);
        }

        private void Host_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.NewSize.Width > 2 * WindowInset && e.NewSize.Height > 2 * WindowInset)
                UpdateCardLayout(animate: false);
        }

        private void Host_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (e.ExtentHeightChange == 0 || _session is not { } session)
                return;

            if (!session.IsDialog && session.Card.EditScrollViewer == e.OriginalSource)
                UpdateCardLayout(animate: true);
            // Dialog content is measured on open, before its bindings have been applied;
            // fit the card again once the real text is laid out.
            else if (session.IsDialog)
                UpdateCardLayout(animate: false);
        }

        private void UpdateCardLayout(bool animate)
        {
            if (_session is not { } session || _closing || _waitingForDraft || _revealPending)
                return;

            var layout = GetLayout(session);
            if (layout == _layout)
                return;

            var from = CurrentCardBounds;
            SetLayout(layout);
            if (animate && UiAnimations.ShouldAnimate(this))
                AnimateBounds(from, layout, ResizeDuration);
            else
                ResetBoundsAnimations();
        }

        /// <summary>Whether a modal is shown (including its closing animation).</summary>
        internal bool IsShown => _session != null;

        protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnIsKeyboardFocusWithinChanged(e);
            if (e.NewValue is true || _session == null)
                return;

            // The page behind stays enabled, so keep keyboard focus inside the host, e.g. when the
            // focused control gets disabled. Skip window deactivation: focus returns there on activation.
            // Skip popups too: an open context menu holds the focus, closes when it loses it, and gives it back itself.
            Dispatcher.InvokeAsync(() =>
            {
                if (_session != null && Window.GetWindow(this) is { IsActive: true } &&
                    !(Keyboard.FocusedElement is Visual focused && (IsAncestorOf(focused) || IsInPopup(focused))))
                    Focus();
            }, DispatcherPriority.Input);
        }

        /// <summary>Whether the element is shown in a popup, which has its own native window.</summary>
        private bool IsInPopup(Visual element) =>
            PresentationSource.FromVisual(element) is { } source && source != PresentationSource.FromVisual(this);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Key != Key.Escape || _session is not { } session || !CardContent.IsEnabled)
                return;

            if (session.IsDialog)
            {
                e.Handled = true;
                if (session.Cancel != null)
                    session.Cancel();
                else
                    Close();
            }
            else if (_waitingForDraft)
            {
                e.Handled = true;
                Close();
            }
            else if (session.ViewModel.CancelEditCommand.CanExecute(null))
            {
                e.Handled = true;
                session.ViewModel.CancelEditCommand.Execute(null);
            }
        }
    }
}
