using System.Net;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Samaat.Core.Devices;
using Samaat.Core.NoiseControl;
using Samaat.Handoff;
using Samaat.Handoff.Discovery;
using Samaat.Handoff.Storage;
using Samaat.Mobile.Runtime;
using Samaat.Mobile.Simulation;
using Samaat.Mobile.ViewModels;
using Samaat.Mobile.Views;
using Samaat.Simulator;
using Samaat.UI.Controls;

namespace Samaat.Mobile.Tests;

/// <summary>The second look on the phone: ringed earbuds, noise control on the list and in one row, calmer settings, helpful empty pages.</summary>
public sealed class RoundTwoTests : IAsyncLifetime
{
    private readonly InMemoryBeaconBus _bus = new();
    private MobileRuntime _runtime = null!;
    private MainViewModel _vm = null!;
    private Window _window = null!;

    private async Task StartAsync(SimulatorScenario scenario = SimulatorScenario.Demo, double width = 412)
    {
        var source = new SimulatorDeviceSource(TimeSpan.FromHours(1), FrozenClock.Instance, commandLatency: TimeSpan.Zero, scenario: scenario);
        _runtime = new MobileRuntime([source], new SimulatedPhoneAudio(source.Devices), new PeerStore(null), "Simulated phone", _bus.CreateListener(), new NoMobilePlatform(), FrozenClock.Instance);
        _vm = new MainViewModel(_runtime);
        _vm.Settings.ReduceMotion = true;
        _window = new Window { Width = width, Height = 892, Content = new MainView { DataContext = _vm } };
        _window.Show();
        await _vm.StartAsync();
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

        Dispatcher.UIThread.RunJobs();
    }

    private IEnumerable<T> Shown<T>(Visual? root = null) where T : Visual => (root ?? _window).GetVisualDescendants().OfType<T>().Where(v => v.IsEffectivelyVisible);

    private DeviceItemViewModel Device(string name) => _vm.Devices.Single(d => d.Name == "Simulated " + name);

    private DeviceItemViewModel Open(string name)
    {
        _vm.OpenCommand.Execute(Device(name));
        Pump();
        return Device(name);
    }

    [AvaloniaFact]
    public async Task EachEarbudHasItsOwnRing_AndAHeadsetOne()
    {
        await StartAsync();

        var buds = Open("Buds Pro");
        Assert.Equal(buds.Pieces.Select(p => p.Percent).Order(), Shown<BatteryRing>().Select(r => r.Value).Order());

        var headset = Open("Headset");
        Assert.Equal(headset.SummaryPercent, Assert.Single(Shown<BatteryRing>()).Value);
    }

    [AvaloniaTheory]
    [InlineData(412)]
    [InlineData(320)]
    public async Task NoiseModes_ShareOneRow_AndKeepTheirNames(double width)
    {
        await StartAsync(width: width);
        var buds = Open("Buds Pro");

        var tiles = Shown<Button>().Where(b => b.Classes.Contains("key")).ToList();

        Assert.Equal(["Noise cancelling", "Adaptive", "Transparency", "Off"], tiles.Select(AutomationProperties.GetName));
        Assert.Single(tiles.Select(t => t.TranslatePoint(default, _window)!.Value.Y).Distinct());
        Assert.All(tiles, t => Assert.True(t.Bounds.Height >= 44));
        tiles[1].Command!.Execute(null);
        Pump();
        Assert.Equal("Adaptive is on", buds.NoiseStatusText);
        Assert.Equal(NoiseControlPresentation.Description(NoiseMode.Adaptive), buds.NoiseDescription);
    }

    [AvaloniaFact]
    public async Task TheList_ChangesNoiseControl_WithoutLeavingIt()
    {
        await StartAsync();
        var card = Shown<Border>().Single(b => b.Classes.Contains("deviceCard") && b.DataContext == Device("Buds Pro"));

        var keys = Shown<Button>(card).Where(b => b.Classes.Contains("key")).ToList();
        Assert.Equal(4, keys.Count);
        Assert.All(keys, k => Assert.True(k.Bounds is { Width: >= 44, Height: >= 44 }));
        keys[0].Command!.Execute(null);
        Pump();

        Assert.True(_vm.ShowDeviceList);
        Assert.Equal("Noise cancelling is on", Device("Buds Pro").NoiseStatusText);
        Assert.Equal(["Cancelling", "Adaptive", "Transparency", "Off"], keys.Select(k => k.GetVisualDescendants().OfType<TextBlock>().Single().Text));
        Assert.Equal([true, false, false, false], keys.Select(k => k.Classes.Contains("selected")));
    }

    [AvaloniaFact]
    public async Task TheList_OffersNoNoiseControl_WhereItCantChangeIt()
    {
        await StartAsync();
        ((SimulatedEarbudDevice)Device("Buds Pro").Device).SetConnected(false);
        Pump();

        foreach (var name in new[] { "Buds Pro", "Headset" }) // away, and without noise control
        {
            var card = Shown<Border>().Single(b => b.Classes.Contains("deviceCard") && b.DataContext == Device(name));
            Assert.DoesNotContain(Shown<Button>(card), b => b.Classes.Contains("key"));
        }
    }

    [AvaloniaFact]
    public async Task ARefusedChoice_SaysSoOnTheList()
    {
        await StartAsync();
        var buds = Device("Buds Pro");
        ((SimulatedNoiseControl)buds.Device.GetFeature<INoiseControlFeature>()!).FailNextCommand = true;
        var card = Shown<Border>().Single(b => b.Classes.Contains("deviceCard") && b.DataContext == buds);

        await buds.NoiseModes[0].SelectCommand.ExecuteAsync(null);
        Pump();

        Assert.NotNull(buds.CardErrorText);
        Assert.Contains(buds.CardErrorText, Shown<TextBlock>(card).Select(t => t.Text));
        Assert.True(buds.NoiseModes[^1].IsSelected);
    }

    [AvaloniaFact]
    public async Task AwayBuds_ShowTheirLastLevels_AsOldOnes()
    {
        await StartAsync();
        var buds = Open("Buds Pro");
        Assert.Equal("In use", buds.Pieces[0].Meta);

        ((SimulatedEarbudDevice)buds.Device).SetConnected(false);
        Pump();

        Assert.Equal("", buds.Pieces[0].Meta);
        Assert.Equal("The last levels this phone read", buds.BatteryReasonText);
    }

    [AvaloniaFact]
    public async Task TheModes_StandSideBySide_AndTheLinksHaveNoLineUnderThem()
    {
        await StartAsync();
        _vm.ShowSettingsCommand.Execute(null);
        Pump();

        var modes = Shown<Button>().Where(b => b.Classes.Contains("themeTile")).ToList();
        Assert.Equal(["System", "Light", "Dark"], modes.Select(AutomationProperties.GetName));
        Assert.Single(modes.Select(m => m.TranslatePoint(default, _window)!.Value.Y).Distinct());
        var links = Shown<HyperlinkButton>().ToList();
        Assert.Equal(2, links.Count);
        Assert.All(links.SelectMany(l => l.GetVisualDescendants().OfType<TextBlock>()), t => Assert.True(t.TextDecorations is null or { Count: 0 }));
    }

    [AvaloniaFact]
    public async Task EmptyPages_SayWhatToDo()
    {
        await StartAsync(SimulatorScenario.Empty);
        List<string> Steps() => [.. Shown<Border>().Where(b => b.Classes.Contains("stepNumber")).Select(b => ((TextBlock)b.Child!).Text!)];
        Assert.Equal(["1", "2", "3"], Steps());

        _vm.ShowComputerCommand.Execute(null);
        Pump();

        Assert.Equal(["1", "2", "3"], Steps());
    }

    [AvaloniaFact]
    public async Task BluetoothOff_FillsTheEmptyPage_AndIsAStripOverTheOthers()
    {
        await StartAsync(SimulatorScenario.Empty);
        ((SimulatedPhoneAudio)_runtime.Audio).IsBluetoothOn = false;
        await _vm.StartAsync();
        Pump();

        Assert.True(_vm.ShowBlocked);
        Assert.Single(Shown<TextBlock>(), t => t.Text == "Bluetooth is off");
        Assert.Contains(Shown<Button>(), b => b.Content as string == "Turn on");

        _vm.ShowSettingsCommand.Execute(null);
        Pump();
        Assert.True(_vm.ShowBanner);
        Assert.Single(Shown<TextBlock>(), t => t.Text == "Bluetooth is off");
    }
}
