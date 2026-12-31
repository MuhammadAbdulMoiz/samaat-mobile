using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Samaat.UI.Controls;

namespace Samaat.Mobile.Controls;

/// <summary>
/// The shared <see cref="Turntable"/> under a finger. On a page that scrolls, a finger on the earbuds usually means the page,
/// so the turntable gets to see a touch only once it clearly goes sideways; up and down stays the page's. A touch that starts
/// at the screen's edge is the phone's own back gesture and turns nothing, and a second finger is ignored.
/// </summary>
public sealed class TouchTurn : Decorator
{
    /// <summary>How far a finger goes before it's clear which way it means.</summary>
    private const double Slop = 8;

    /// <summary>Sideways has to be this much more than up or down.</summary>
    private const double Sideways = 1.3;

    /// <summary>Android's back gesture starts within 24 to 40 of the edge, depending on the person's setting; Apple's within 20.</summary>
    public const double Edge = 40;

    private IPointer? _finger;
    private Point _start;
    private Way _way;

    private enum Way
    {
        Unclear,
        Turns,
        Elsewhere,
    }

    public TouchTurn()
    {
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
        AddHandler(PointerCaptureLostEvent, OnLost, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private Turntable? Table => Child as Turntable;

    /// <summary>
    /// Stops at the front, at once: the page is out of sight, where a turn that goes on costs battery for nobody. It's the
    /// turntable's own Home key, without the movement.
    /// </summary>
    public void Rest()
    {
        if (Table is not { CanTurn: true } table || (!table.IsMoving && table.Angle % 360 == 0))
        {
            return;
        }

        table.SetValue(Motion.PaceProperty, 0);
        table.RaiseEvent(new KeyEventArgs { RoutedEvent = KeyDownEvent, Key = Key.Home });
        table.ClearValue(Motion.PaceProperty);
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Mouse)
        {
            return; // the turntable knows what a mouse means
        }

        if (_finger is not null && _finger != e.Pointer)
        {
            e.Handled = true;
            return;
        }

        _finger = e.Pointer;
        _start = e.GetPosition(TopLevel.GetTopLevel(this));
        _way = TopLevel.GetTopLevel(this) is { } root && (_start.X < Edge || _start.X > root.Bounds.Width - Edge) ? Way.Elsewhere : Way.Unclear;
        e.Handled = _way == Way.Elsewhere; // otherwise the turntable sees it, so a touch still stops a glide
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (e.Pointer.Type == PointerType.Mouse)
        {
            return;
        }

        if (e.Pointer == _finger && _way == Way.Unclear)
        {
            var went = e.GetPosition(TopLevel.GetTopLevel(this)) - _start;
            var (across, along) = (Math.Abs(went.X), Math.Abs(went.Y));
            _way = across >= Slop && across > along * Sideways ? Way.Turns
                : along >= Slop ? Way.Elsewhere
                : Way.Unclear;
        }

        if (e.Pointer == _finger && _way == Way.Turns)
        {
            e.PreventGestureRecognition(); // from here the page doesn't scroll under it
            return;
        }

        // Only the turntable stops hearing about it: the page's scrolling listens to handled touches too
        e.Handled = true;
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e) => Forget(e.Pointer);

    private void OnLost(object? sender, PointerCaptureLostEventArgs e) => Forget(e.Pointer);

    private void Forget(IPointer pointer)
    {
        if (pointer == _finger)
        {
            _finger = null;
        }
    }
}
