using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;

namespace Samaat.Mobile.Tests;

/// <summary>
/// A finger on the screen, through the same door a real touch comes in by: the headless window has calls for a mouse
/// only, and Avalonia keeps its raw touch types out of the public API.
/// </summary>
internal sealed class Finger(Window window, long id = 7)
{
    private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Assembly Base = typeof(InputElement).Assembly;
    private static readonly Type Kind = Base.GetType("Avalonia.Input.Raw.RawPointerEventType", true)!;
    private static readonly Type Touch = Base.GetType("Avalonia.Input.Raw.RawTouchEventArgs", true)!;

    private readonly object _device = Activator.CreateInstance(Base.GetType("Avalonia.Input.TouchDevice", true)!)!;
    private ulong _time = 1000;

    public void Down(Point at) => Send("TouchBegin", at);

    public void Move(Point to) => Send("TouchUpdate", to);

    public void Up(Point at) => Send("TouchEnd", at);

    private void Send(string kind, Point at)
    {
        var args = Touch.GetConstructors(Any).First(c => c.GetParameters() is { Length: 7 } p && p[4].ParameterType == typeof(Point))
            .Invoke([_device, _time += 16, window, Enum.Parse(Kind, kind), at, RawInputModifiers.None, id]);
        var platform = typeof(TopLevel).GetProperty("PlatformImpl", Any)!.GetValue(window)!;
        var input = (Delegate)platform.GetType().GetProperty("Input", Any)!.GetValue(platform)!;
        input.DynamicInvoke(args);
        Dispatcher.UIThread.RunJobs();
    }
}
