using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;

namespace Samaat.Mobile.Controls;

/// <summary>
/// The app behind a sheet. While it's covered it looks the same, but a screen reader and the Tab key don't get to it: they
/// would otherwise wander off to things that a finger can't reach either.
/// </summary>
public sealed class CoveredPage : Decorator
{
    public static readonly StyledProperty<bool> IsCoveredProperty = AvaloniaProperty.Register<CoveredPage, bool>(nameof(IsCovered));

    public bool IsCovered
    {
        get => GetValue(IsCoveredProperty);
        set => SetValue(IsCoveredProperty, value);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsCoveredProperty)
        {
            KeyboardNavigation.SetTabNavigation(this, IsCovered ? KeyboardNavigationMode.None : KeyboardNavigationMode.Continue);
            (ControlAutomationPeer.FromElement(this) as Peer)?.Changed();
        }
    }

    private sealed class Peer(CoveredPage owner) : ControlAutomationPeer(owner)
    {
        public void Changed() => RaiseChildrenChangedEvent();

        protected override IReadOnlyList<AutomationPeer> GetOrCreateChildrenCore() => owner.IsCovered ? [] : base.GetOrCreateChildrenCore() ?? [];
    }
}
