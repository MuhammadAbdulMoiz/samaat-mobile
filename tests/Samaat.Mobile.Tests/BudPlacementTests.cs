using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using Samaat.Core.Battery;
using Samaat.Core.Capabilities;
using Samaat.Core.Devices;
using Samaat.Core.Profiles;
using Samaat.Handoff.Discovery;
using Samaat.Handoff.Storage;
using Samaat.Mobile.Runtime;
using Samaat.Mobile.Simulation;
using Samaat.Mobile.ViewModels;
using Samaat.Mobile.Views;
using Samaat.UI.Controls;
using Samaat.UI.Solids;

namespace Samaat.Mobile.Tests;

/// <summary>A bud that isn't in use stands in the case on the phone's page too, and comes out when it connects.</summary>
public sealed class BudPlacementTests : IAsyncLifetime
{
    private readonly FakeTimeProvider _time = new();
    private readonly Buds _buds = new();
    private MobileRuntime _runtime = null!;
    private MainViewModel _vm = null!;
    private Window _window = null!;

    private DeviceItemViewModel Item => _vm.Devices.Single();

    private HeldBuds Held => Item.CasePiece!.Solid!.Holds;

    /// <summary>Earbuds that say what the test wants them to.</summary>
    internal sealed class Buds : IEarbudDevice, IBatteryFeature, IDeviceSource
    {
        public DeviceIdentity Identity { get; } = new("id", "ParadoX-E", "Audionic");
        public ConnectionState Connection { get; private set; } = ConnectionState.Connected;
        public IReadOnlyCollection<IFeature> Features => [this];
        public event EventHandler? ConnectionChanged;
        public IReadOnlySet<BatteryComponent> Components { get; } = new HashSet<BatteryComponent> { BatteryComponent.Left, BatteryComponent.Right, BatteryComponent.Case };
        public bool ComponentsAreExhaustive => true;
        public CapabilitySource Source => CapabilitySource.RuntimeQuery;
        public Verification Verification => Verification.Unverified;
        public BatteryState Current { get; private set; } = BatteryState.Empty;
        public event EventHandler<BatteryState>? Changed;
        public string Name => "Test";
        public event EventHandler? DevicesChanged { add { } remove { } }
        public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<IEarbudDevice>> DiscoverAsync(CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<IEarbudDevice>>([this]);
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public void Say(BudStatus left, BudStatus right, ChargingState charging = ChargingState.Unknown)
        {
            var now = DateTimeOffset.UnixEpoch;
            Current = BatteryState.Empty.With([
                new(BatteryComponent.Left, 90, now, charging, left), new(BatteryComponent.Right, 80, now, charging, right), new(BatteryComponent.Case, 60, now)]);
            Changed?.Invoke(this, Current);
        }

        public void Connect(bool connected)
        {
            Connection = connected ? ConnectionState.Connected : ConnectionState.Disconnected;
            ConnectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private async Task ShowAsync(bool model = true, bool still = true, double width = 412)
    {
        _runtime = new MobileRuntime([_buds], new SimulatedPhoneAudio([]), new PeerStore(null), "Simulated phone", new InMemoryBeaconBus().CreateListener(), new NoMobilePlatform(),
            _time, profiles: DeviceProfileDb.Load(Path.Combine(AppContext.BaseDirectory, "devices")))
        {
            Models = new ModelSpeed(_ => Task.FromResult<TimeSpan?>(model ? TimeSpan.Zero : null)),
        };
        _vm = new MainViewModel(_runtime);
        _vm.Settings.ReduceMotion = still;
        _window = new Window { Width = width, Height = 860, Content = new MainView { DataContext = _vm } };
        _window.Show();
        await _vm.StartAsync();
        Pump();
        LookTests.Pick(Item, "Another model", "Audionic", "Audionic ParadoX-E");
        _vm.OpenCommand.Execute(Item);
        await Item.PendingModel;
        Pump();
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

    private static void Pump()
    {
        for (var i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private void Pass(double seconds)
    {
        for (var t = 0.0; t < seconds; t += 0.1)
        {
            _time.Advance(TimeSpan.FromSeconds(0.1));
            Dispatcher.UIThread.RunJobs();
        }
    }

    private Panel Standing(string side) => _window.GetVisualDescendants().OfType<Panel>().Single(p => p.Classes.Contains("standing") && p.Classes.Contains(side) && p.IsEffectivelyVisible);

    private StandingImage Picture(string side) => Standing(side).GetVisualDescendants().OfType<StandingImage>().Single();

    private bool Shows(string text) => _window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == text);

    [AvaloniaFact]
    public async Task OneBudConnected_StandsOutside_AndTheOtherInTheCase()
    {
        _buds.Say(BudStatus.Connected, BudStatus.InCase);
        await ShowAsync();

        Assert.Equal((false, true, HeldBuds.Right), (Item.LeftBud.IsStored, Item.RightBud.IsStored, Held));
        Assert.False(Item.RightBud.IsEntering); // how it is at first isn't a movement
        Assert.Equal((1, 0), (Picture("left").Opacity, Picture("right").Opacity));
        Assert.True(Shows("Left bud"));
        Assert.True(Shows("Right · in the case"));
        Assert.Contains(_window.GetVisualDescendants().OfType<Control>(), c => AutomationProperties.GetName(c) == "Right bud, 80 percent, in the case"); // its level can still be read
    }

    [AvaloniaFact]
    public async Task ItComesOutAtOnce_AndGoesBackOnlyWhenTheEarbudsStillSaySo()
    {
        _buds.Say(BudStatus.Connected, BudStatus.InCase);
        await ShowAsync();
        var right = Item.RightBud;

        _buds.Say(BudStatus.Connected, BudStatus.Connected);
        Pump();
        Assert.Equal((false, true, HeldBuds.None), (right.IsStored, right.IsLeaving, Held));
        Pass(1.5);
        Assert.False(right.IsLeaving);

        // A reading that drops out for a moment moves nothing
        _buds.Say(BudStatus.Connected, BudStatus.Disconnected);
        Pass(2);
        _buds.Say(BudStatus.Connected, BudStatus.Connected);
        Pass(5);
        Assert.Equal((false, false, HeldBuds.None), (right.IsStored, right.IsEntering, Held));

        _buds.Say(BudStatus.Connected, BudStatus.Disconnected);
        Pass(2.5);
        Assert.Equal("Right bud", right.Caption); // the words change with the picture
        Pass(3);
        Assert.Equal((true, false, HeldBuds.Right, "Right · not connected"), (right.IsStored, right.IsEntering, Held, right.Caption));
    }

    [AvaloniaFact]
    public async Task ChargingBuds_AreInTheCase_AndNeitherBudConnected_MakesNoSense()
    {
        _buds.Say(BudStatus.Unknown, BudStatus.Unknown);
        await ShowAsync();
        Assert.Equal(HeldBuds.None, Held); // they don't say: as it always was

        _buds.Say(BudStatus.Disconnected, BudStatus.Disconnected);
        Pass(6);
        Assert.Equal((HeldBuds.None, "Left bud"), (Held, Item.LeftBud.Caption));

        _buds.Say(BudStatus.Unknown, BudStatus.Unknown, ChargingState.Charging);
        Pass(6);
        Assert.Equal(HeldBuds.Both, Held);
    }

    [AvaloniaFact]
    public async Task EarbudsThatArentConnected_AreBothInTheCase_AndComeOutWhenTheyConnect()
    {
        _buds.Say(BudStatus.Unknown, BudStatus.Unknown);
        await ShowAsync();

        _buds.Connect(false);
        Pass(6);
        Assert.Equal((HeldBuds.Both, "Left bud"), (Held, Item.LeftBud.Caption));

        _buds.Connect(true);
        Pump();
        Assert.Equal((HeldBuds.None, true, true), (Held, Item.LeftBud.IsLeaving, Item.RightBud.IsLeaving));
    }

    /// <summary>A slow phone keeps the pictures, whose case is drawn empty: there the bud stays on its ring and the words say where it is.</summary>
    [AvaloniaFact]
    public async Task WithoutAModel_TheBudStaysOnItsRing()
    {
        _buds.Say(BudStatus.Connected, BudStatus.InCase);
        await ShowAsync(model: false);

        Assert.Equal((false, 1, "Right · in the case"), (Item.RightBud.IsStored, Picture("right").Opacity, Item.RightBud.Caption));
    }

    /// <summary>It moves from the case to its ring: on its way it's smaller and over the case, and at the end it is where it always was.</summary>
    [AvaloniaFact]
    public async Task OnItsWay_ItComesFromTheCase()
    {
        _buds.Say(BudStatus.Connected, BudStatus.InCase);
        await ShowAsync(still: false);

        _buds.Say(BudStatus.Connected, BudStatus.Connected);
        Pump();
        var right = Picture("right");
        Assert.True(Motion.GetSlide(right) < -40, $"It starts at the case, not at {Motion.GetSlide(right)}");
        Assert.True(Motion.GetSize(right) < 0.7);
        Assert.Equal(0, Motion.GetSlide(Picture("left"))); // the other one stays

        for (var i = 0; i < 200 && Motion.GetSlide(right) != 0; i++)
        {
            await Task.Delay(20);
            Pump();
        }

        Assert.Equal((0, 0, 1), (Motion.GetSlide(right), Motion.GetRise(right), Motion.GetSize(right)));
    }

    /// <summary>When the pair connects, both come out together.</summary>
    [AvaloniaFact]
    public async Task ThePairConnects_BothComeOut()
    {
        _buds.Say(BudStatus.Connected, BudStatus.Connected);
        _buds.Connect(false);
        await ShowAsync(still: false);

        _buds.Connect(true);
        Pump();
        Assert.True(Motion.GetSlide(Picture("left")) > 40);
        Assert.True(Motion.GetSlide(Picture("right")) < -40);
    }

    /// <summary>The longest words fit a narrow phone without pushing the case's level aside.</summary>
    [AvaloniaTheory]
    [InlineData(412)]
    [InlineData(320)]
    public async Task TheWordsFit(double width)
    {
        _buds.Say(BudStatus.Disconnected, BudStatus.Connected);
        await ShowAsync(width: width);

        var words = _window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.IsEffectivelyVisible && t.Text == "Left · not connected");
        Assert.True(words.TextLayout.TextLines.Count == 1 && words.TextLayout.WidthIncludingTrailingWhitespace <= words.Bounds.Width + 0.5);
        var left = words.TransformToVisual(_window)!.Value.Transform(default).X;
        Assert.True(left >= 0, $"starts at {left}");
    }
}
