using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Samaat.Handoff.Discovery;
using Samaat.Handoff.Storage;
using Samaat.Mobile.Controls;
using Samaat.Mobile.Runtime;
using Samaat.Mobile.Simulation;
using Samaat.Mobile.ViewModels;
using Samaat.Mobile.Views;
using Samaat.Simulator;
using Samaat.UI.Controls;
using Samaat.UI.Solids;

namespace Samaat.Mobile.Tests;

/// <summary>The model on the phone's page turns under a finger, without getting in the way of the page or the phone.</summary>
public sealed class TurningTests : IAsyncLifetime
{
    private MobileRuntime _runtime = null!;
    private MainViewModel _vm = null!;
    private Window _window = null!;

    private Turntable Table => _window.GetVisualDescendants().OfType<Turntable>().Single();

    private ScrollViewer Scroller => _window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "Scroller");

    private IEnumerable<StandingImage> Pieces => Table.GetVisualDescendants().OfType<StandingImage>().Where(p => p.IsEffectivelyVisible);

    private DeviceItemViewModel Buds => _vm.Devices.Single(d => d.Name == "Simulated Buds Pro");

    private async Task StartAsync(bool still = false, ModelSpeed? speed = null, Func<string, bool>? unpack = null, double width = 412, bool open = true)
    {
        var source = new SimulatorDeviceSource(TimeSpan.FromHours(1), FrozenClock.Instance, commandLatency: TimeSpan.Zero);
        _runtime = new MobileRuntime([source], new SimulatedPhoneAudio(source.Devices), new PeerStore(null), "Simulated phone", new InMemoryBeaconBus().CreateListener(), new NoMobilePlatform(),
            FrozenClock.Instance, profiles: Samaat.Core.Profiles.DeviceProfileDb.Load(Path.Combine(AppContext.BaseDirectory, "devices")))
        {
            Models = speed ?? new ModelSpeed(_ => Task.FromResult<TimeSpan?>(TimeSpan.FromMilliseconds(5))),
            UnpackShape = unpack ?? File.Exists,
        };
        _vm = new MainViewModel(_runtime);
        _vm.Settings.ReduceMotion = still;
        _window = new Window { Width = width, Height = 780, Content = new MainView { DataContext = _vm } };
        _window.Show();
        await _vm.StartAsync();
        Tick();
        LookTests.Pick(Buds, "Another model", "Audionic", "Audionic ParadoX-E");
        if (open)
        {
            _vm.OpenCommand.Execute(Buds);
            Tick();
            await UntilAsync(() => Pieces.Count() == 3 && Pieces.All(p => p.IsSolid), 20_000);
        }
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _window?.Close();
        _vm?.Dispose();
        if (_runtime is not null)
        {
            await _runtime.DisposeAsync();
        }
    }

    private static void Tick()
    {
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task UntilAsync(Func<bool> done, int milliseconds = 8000)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(clock.ElapsedMilliseconds < milliseconds, "It never got there");
            Tick();
            await Task.Delay(5);
        }
    }

    private Point Middle => Table.TranslatePoint(new Point(Table.Bounds.Width / 2, 120), _window)!.Value;

    private Finger Drag(Point from, params Point[] by)
    {
        var finger = new Finger(_window);
        finger.Down(from);
        foreach (var step in by)
        {
            finger.Move(from + step);
        }

        return finger;
    }

    [AvaloniaFact]
    public async Task AFingerThatGoesSideways_TurnsThem_AndThePageStaysPut()
    {
        await StartAsync();
        Assert.True(Scroller.Extent.Height > Scroller.Viewport.Height + 100);

        var finger = Drag(Middle, new(10, 1), new(40, 6), new(90, 30));

        Assert.InRange(Table.Angle, 40, 130);
        Assert.Equal(0, Scroller.Offset.Y);
        finger.Up(Middle + new Point(90, 30));
        await UntilAsync(() => !Table.IsMoving);
    }

    [AvaloniaFact]
    public async Task AFingerThatGoesUp_ScrollsThePage_AndTurnsNothing_HoweverItGoesOn()
    {
        await StartAsync();

        var finger = Drag(Middle, new(3, -12), new(20, -60), new(120, -90));

        Assert.True(Scroller.Offset.Y > 30, $"{Scroller.Offset.Y}");
        Assert.Equal(0, Table.Angle);
        finger.Up(Middle + new Point(120, -90));
        Assert.Equal(0, Table.Angle);
    }

    [AvaloniaFact]
    public async Task ASlantedFinger_IsThePages()
    {
        await StartAsync();

        Drag(Middle, new(7, -7), new(30, -32), new(70, -80));

        Assert.Equal(0, Table.Angle);
        Assert.True(Scroller.Offset.Y > 30);
    }

    [AvaloniaTheory]
    [InlineData(12)]
    [InlineData(400)]
    public async Task TheEdgeOfTheScreen_BelongsToThePhonesBackGesture(double x)
    {
        await StartAsync();
        var from = new Point(x, Middle.Y);
        var inwards = x < 200 ? 1 : -1;

        Drag(from, new(20 * inwards, 0), new(120 * inwards, 2));

        Assert.Equal(0, Table.Angle);
    }

    [AvaloniaFact]
    public async Task ASecondFinger_ChangesNothing()
    {
        await StartAsync();
        var first = Drag(Middle, new(12, 0), new(60, 0));
        var angle = Table.Angle;

        var second = new Finger(_window, 8);
        second.Down(Middle + new Point(-80, 0));
        second.Move(Middle + new Point(-140, 0));
        Assert.Equal(angle, Table.Angle);

        first.Move(Middle + new Point(80, 0));
        Assert.True(Table.Angle > angle);
    }

    [AvaloniaFact]
    public async Task WithReduceMotion_ItFollowsTheFinger_AndStopsWithIt()
    {
        await StartAsync(still: true);

        var finger = Drag(Middle, new(12, 0), new(60, 0), new(110, 0));
        finger.Up(Middle + new Point(110, 0));

        Assert.False(Table.IsMoving);
        Assert.NotEqual(0, Table.Angle);
    }

    [AvaloniaFact]
    public async Task TheTurnKey_TurnsThemRound_IsBigEnough_AndHasAName()
    {
        await StartAsync();
        var key = _window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "TurnButton");
        Assert.True(key.IsEffectivelyVisible && key.Bounds is { Width: >= 44, Height: >= 44 });
        Assert.Equal("Turn around", AutomationProperties.GetName(key));
        Assert.Equal("Turn Simulated Buds Pro earbuds", ControlAutomationPeer.CreatePeerForElement(Table).GetName());

        key.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await UntilAsync(() => Table.Angle > 30);
        await UntilAsync(() => !Table.IsMoving);

        Assert.Equal(0, Table.Angle % 360);
    }

    [AvaloniaFact]
    public async Task LeavingThePage_StopsTheTurn_AtTheFront()
    {
        await StartAsync();
        Table.TurnAround();
        await UntilAsync(() => Table.Angle > 20);

        _vm.GoBack();
        Dispatcher.UIThread.RunJobs();

        Assert.False(Table.IsMoving);
        Assert.Equal(0, Table.Angle % 360);
    }

    [AvaloniaFact]
    public async Task OnTheList_NoModelIsBuilt()
    {
        var asked = 0;
        await StartAsync(speed: new ModelSpeed(_ =>
        {
            asked++;
            return Task.FromResult<TimeSpan?>(TimeSpan.Zero);
        }), open: false);
        await Task.Delay(100);
        Tick();

        Assert.Equal(0, asked);
        Assert.All(_vm.Devices, d => Assert.Null(d.LeftPiece?.Solid ?? d.WholeSolid));
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ASlowPhone_OrAMissingFile_KeepsTheStillPicture(bool slow)
    {
        await StartAsync(speed: slow ? new ModelSpeed(_ => Task.FromResult<TimeSpan?>(TimeSpan.FromMilliseconds(80))) : null,
            unpack: slow ? null : _ => false, open: false);

        _vm.OpenCommand.Execute(Buds);
        await Buds.PendingModel;
        for (var i = 0; i < 20; i++)
        {
            Tick();
            await Task.Delay(10);
        }

        Assert.Equal(3, Pieces.Count());
        Assert.All(Pieces, p => Assert.True(p is { IsSolid: false, Source: not null }));
        Assert.False(Table.CanTurn);
        Assert.False(_window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "TurnButton").IsEffectivelyVisible);
        Drag(Middle, new(12, 0), new(90, 0));
        Assert.Equal(0, Table.Angle);
    }

    [AvaloniaFact]
    public async Task ThePhoneIsMeasuredOnce_WithARealModel()
    {
        await StartAsync(open: false);
        var shape = Path.Combine(AppContext.BaseDirectory, "devices", "audionic", "paradox-e.shape");
        var speed = new ModelSpeed();
        Assert.False(await speed.IsEnoughAsync(new SolidPiece(shape + "x", "", ShapeRecipe.Case))); // says nothing about the phone

        var fast = await speed.IsEnoughAsync(new SolidPiece(shape, "", ShapeRecipe.Case));

        Assert.Equal(fast, await speed.IsEnoughAsync(new SolidPiece(shape + "x", "", ShapeRecipe.Case)));
    }

    /// <summary>The first drawings are slow on every phone; what counts is how it goes on. One hiccup, or one lucky drawing, doesn't.</summary>
    [Theory]
    [InlineData(20, 200, 90, 60, 45, 30, 20)]
    [InlineData(75, 200, 75)]
    [InlineData(75, 20, 75)]
    [InlineData(1000, 1000)]
    public void ThePhonesSpeed_IsWhatItSettlesAt(int settled, params int[] drawings)
    {
        var count = 0;

        var speed = ModelSpeed.Settled(i =>
        {
            count++;
            return TimeSpan.FromMilliseconds(i == 9 ? 300 : drawings[Math.Min(i, drawings.Length - 1)]);
        });

        Assert.Equal(settled, speed.TotalMilliseconds);
        Assert.InRange(count, 5, 20); // a moment, not a wait
    }

    [AvaloniaFact]
    public async Task ABatteryReading_LeavesTheModelAlone()
    {
        await StartAsync();
        var piece = Pieces.First();
        var solid = piece.Solid;

        await Buds.RefreshBatteryCommand.ExecuteAsync(null);
        Tick();

        Assert.Equal(solid, piece.Solid);
        Assert.True(piece.IsSolid);
    }
}
