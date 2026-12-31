using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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

namespace Samaat.Mobile.Tests;

/// <summary>Disconnect on the phone: "Connected" under the earbuds opens a sheet, and the page says how it went.</summary>
public sealed class LinkSheetTests : IAsyncLifetime
{
    private readonly NoMobilePlatform _platform = new();
    private MobileRuntime _runtime = null!;
    private MainViewModel _vm = null!;
    private Window _window = null!;

    private SimulatedPhoneAudio Audio => (SimulatedPhoneAudio)_runtime.Audio;

    private DeviceItemViewModel Buds => _vm.Devices.Single(d => d.Name == "Simulated Buds Pro");

    private T Named<T>(string name) where T : Control => _window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private async Task StartAsync(double width = 412)
    {
        var source = new SimulatorDeviceSource(TimeSpan.FromHours(1), FrozenClock.Instance, commandLatency: TimeSpan.Zero);
        _runtime = new MobileRuntime([source], new SimulatedPhoneAudio(source.Devices), new PeerStore(null), "Simulated phone", new InMemoryBeaconBus().CreateListener(), _platform, FrozenClock.Instance);
        _vm = new MainViewModel(_runtime);
        _vm.Settings.ReduceMotion = true;
        _window = new Window { Width = width, Height = 780, Content = new MainView { DataContext = _vm } };
        _window.Show();
        await _vm.StartAsync();
        Pump();
        _vm.OpenCommand.Execute(Buds);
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
        for (var i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }

        Dispatcher.UIThread.RunJobs();
    }

    private void Tap(Control control)
    {
        var at = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), _window)!.Value;
        _window.MouseDown(at, MouseButton.Left);
        _window.MouseUp(at, MouseButton.Left);
        Pump();
    }

    [AvaloniaFact]
    public async Task ConnectedOpensTheSheet_AndDisconnectInItEndsTheLink()
    {
        await StartAsync();
        var chip = Named<Button>("LinkChip");
        Assert.True(chip.IsEffectivelyVisible && chip.Bounds.Height >= 44);
        Assert.DoesNotContain(_window.GetVisualDescendants().OfType<Button>(), b => b.Name == "EndLink" && b.IsEffectivelyVisible);

        Tap(chip);
        var end = Named<Button>("EndLink");
        Assert.True(Buds.IsLinkSheetOpen && end.IsEffectivelyVisible);
        // Down where a thumb is
        Assert.True(end.TranslatePoint(default, _window)!.Value.Y > _window.Height * 0.6);
        Tap(end);

        Assert.False(Buds.IsConnected);
        Assert.False(Buds.IsLinkSheetOpen);
        Assert.False(chip.IsEffectivelyVisible);
        Assert.Equal("Disconnected", Buds.LinkNoteText);
        var connect = Named<Border>("LinkNote").GetVisualDescendants().OfType<Button>().Single();
        Assert.True(connect.IsEffectivelyVisible);
        Tap(connect);
        Assert.True(Buds.IsConnected);
        Assert.False(Named<Border>("LinkNote").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task EarbudsThatLeftByThemselves_AreNotSaidToBeDisconnectedByAnybody()
    {
        await StartAsync();

        ((SimulatedEarbudDevice)Buds.Device).SetConnected(false);
        Pump();

        Assert.Equal("Not connected", Buds.LinkNoteText);
    }

    [AvaloniaFact]
    public async Task TheBackGesture_ATapBesideIt_AndItsKey_CloseTheSheet_AndNothingElse()
    {
        await StartAsync();
        foreach (var close in new Action[]
                 {
                     () => Assert.True(_vm.GoBack()),
                     () => { _window.MouseDown(new Point(200, 60), MouseButton.Left); _window.MouseUp(new Point(200, 60), MouseButton.Left); },
                     () => Tap(Named<Button>("CloseSheet")),
                 })
        {
            Tap(Named<Button>("LinkChip"));
            Assert.True(Buds.IsLinkSheetOpen);
            close();
            Pump();
            Assert.False(Buds.IsLinkSheetOpen);
            Assert.True(_vm.ShowDevice && Buds.IsConnected);
        }

        Assert.True(_vm.GoBack());
        Assert.False(_vm.ShowDevice);
    }

    [AvaloniaFact]
    public async Task WhileTheSheetIsOpen_AScreenReaderHearsOnlyTheSheet()
    {
        await StartAsync();
        IReadOnlyList<string?> Heard()
        {
            var names = new List<string?>();
            void Walk(AutomationPeer peer)
            {
                names.Add(peer.GetName());
                foreach (var child in peer.GetChildren())
                {
                    Walk(child);
                }
            }

            Walk(ControlAutomationPeer.CreatePeerForElement(_window));
            return names;
        }

        Assert.Contains("Diagnostics", Heard());
        Tap(Named<Button>("LinkChip"));

        var heard = Heard();
        Assert.DoesNotContain("Diagnostics", heard);
        Assert.Contains("Disconnect", heard);
        Assert.Contains("Close", heard);
        Assert.Same(Named<Button>("EndLink"), _window.FocusManager!.GetFocusedElement());
        _vm.GoBack();
        Pump();
        Assert.Contains("Diagnostics", Heard());
    }

    [AvaloniaFact]
    public async Task WhereAndroidLeavesItToThePerson_TheSheetSaysSo_WaitsForThem_AndLetsThemChangeTheirMind()
    {
        _platform.CanDisconnect = false;
        await StartAsync();
        var slow = Audio.SlowDisconnect = new TaskCompletionSource();
        Tap(Named<Button>("LinkChip"));
        Assert.StartsWith("Android leaves this to you", Buds.LinkSheetText);
        Assert.Equal("Open Bluetooth settings", Buds.DisconnectText);

        Tap(Named<Button>("EndLink"));
        Assert.True(Buds.IsLinkBusy && Buds.IsLinkSheetOpen);
        Assert.StartsWith("Waiting for you", Buds.LinkSheetText);
        Tap(Named<Button>("CloseSheet"));
        Assert.False(Buds.IsLinkBusy);
        Assert.Null(Buds.LinkError);
        Assert.True(Buds.IsConnected);

        Tap(Named<Button>("LinkChip"));
        Tap(Named<Button>("EndLink"));
        slow.SetResult();
        Pump();
        Assert.False(Buds.IsConnected || Buds.IsLinkSheetOpen);
    }

    [AvaloniaFact]
    public async Task OnAnIphone_TheSheetShowsTheWay_AndOffersNoButtonThatCantKeepItsWord()
    {
        _platform.CanDisconnect = false;
        _platform.Words = PhoneWording.IPhone;
        await StartAsync();

        Tap(Named<Button>("LinkChip"));

        Assert.StartsWith("Apple leaves this to you: open Control Centre", Buds.LinkSheetText);
        Assert.False(Named<Button>("EndLink").IsEffectivelyVisible);
        ((SimulatedEarbudDevice)Buds.Device).SetConnected(false); // done in Control Centre
        Pump();
        Assert.False(Buds.IsLinkSheetOpen);
    }

    [AvaloniaFact]
    public async Task ADisconnectThatFails_SaysWhyOnThePage_AndOnTheList()
    {
        await StartAsync();
        Audio.FailNextDisconnect = "Android said no.";
        Tap(Named<Button>("LinkChip"));
        Tap(Named<Button>("EndLink"));

        Assert.True(Buds.IsConnected);
        Assert.False(Buds.IsLinkSheetOpen);
        Assert.True(Named<Border>("LinkNote").IsEffectivelyVisible);
        Assert.Equal("Android said no.", Buds.LinkNoteText);
        _vm.GoBack();
        Pump();
        Assert.Contains(_window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Android said no." && t.IsEffectivelyVisible);

        ((SimulatedEarbudDevice)Buds.Device).SetConnected(false);
        Pump();
        Assert.False(Buds.HasCardError);
    }

    [AvaloniaFact]
    public async Task AnotherTab_ClosesTheSheet()
    {
        await StartAsync();
        Tap(Named<Button>("LinkChip"));

        _vm.ShowSettingsCommand.Execute(null);
        Pump();

        Assert.False(Buds.IsLinkSheetOpen);
        Assert.False(Named<Panel>("LinkSheetLayer").IsVisible);
        Assert.False(Named<CoveredPage>("Behind").IsCovered);
    }
}
