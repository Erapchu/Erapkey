using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace Erapkey.WinUI.Helpers;

/// <summary>
/// A clickable <see cref="SettingsCard"/> that UI Automation (Narrator, tests) can invoke: the toolkit's card reports the
/// Invoke pattern but fails it. Invoking runs <see cref="Microsoft.UI.Xaml.Controls.Primitives.ButtonBase.Command"/>,
/// which a click runs too; use the command rather than the Click event.
/// </summary>
public sealed partial class InvokableSettingsCard : SettingsCard
{
    public InvokableSettingsCard() => DefaultStyleKey = typeof(SettingsCard);

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed partial class Peer(InvokableSettingsCard owner) : SettingsCardAutomationPeer(owner), IInvokeProvider
    {
        protected override object? GetPatternCore(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.Invoke && owner.IsClickEnabled ? this : base.GetPatternCore(patternInterface);

        public void Invoke()
        {
            if (owner.IsEnabled && owner.Command is { } command && command.CanExecute(owner.CommandParameter))
                command.Execute(owner.CommandParameter);
        }
    }
}
