using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Automation;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Samaat.Core.Connections;
using Samaat.Core.Devices;
using Samaat.Core.NoiseControl;
using Samaat.Handoff;
using Samaat.Handoff.Discovery;
using Samaat.Handoff.Moving;
using Samaat.Handoff.Protocol;
using Samaat.Handoff.Storage;
using Samaat.Mobile.Runtime;
using Samaat.Mobile.Simulation;
using Samaat.Mobile.ViewModels;
using Samaat.Mobile.Views;
using Samaat.Simulator;
using Samaat.UI.Controls;

namespace Samaat.Mobile.Tests;

/// <summary>
/// The phone app headless, against a real computer-side <see cref="PhoneLinkHost"/> over loopback. Both sides use the
/// simulator, so the same earbuds (by address) exist on each, like a real pair of buds paired with both.
/// </summary>
public sealed class MobileTests : IAsyncLifetime
{
    private const string BudsPro = "02:00:5E:10:00:01";

    private readonly InMemoryBeaconBus _bus = new();
    private readonly SimulatorDeviceSource _computerDevices = new(TimeSpan.FromHours(1));
    private readonly PhoneLinkHost _computer;
    private readonly MobileRuntime _runtime;
    private readonly MainViewModel _viewModel;
    private readonly Window _window;
    private PairingRequest? _request;

    public MobileTests()
    {
        _computer = new PhoneLinkHost(new PeerStore(null),
            new PhoneLinkHostOptions("Desk PC") { BindAddress = IPAddress.Loopback, Port = 0, BeaconInterval = TimeSpan.FromMilliseconds(100) },
            () => _computerDevices.Devices, _bus.CreateSender());
        _computer.PairingRequested += (_, r) => _request = r;
        _computer.Start();

        _runtime = SimulatedMobile.Create(_bus.CreateListener(), time: FrozenClock.Instance,
            clientOptions: new PhoneLinkClientOptions { RetryMin = TimeSpan.FromMilliseconds(100), RetryMax = TimeSpan.FromMilliseconds(500) });
        _viewModel = new MainViewModel(_runtime);
        _window = new Window { Width = 412, Height = 892, Content = new MainView { DataContext = _viewModel } };
        _window.Show();
    }

    private SimulatedEarbudDevice PhoneBuds => (SimulatedEarbudDevice)_runtime.Registry.Devices.Single(d => d.Identity.Details?.Address == BudsPro);

    private SimulatedEarbudDevice ComputerBuds => _computerDevices.Devices.Single(d => d.Identity.Details?.Address == BudsPro);

    private async Task StartAsync()
    {
        await _viewModel.StartAsync();
        Dispatcher.UIThread.RunJobs();
    }

    private static async Task UntilAsync(Func<bool> condition, string what)
    {
        var deadline = Environment.TickCount64 + 15_000;
        while (!condition())
        {
            Assert.True(Environment.TickCount64 < deadline, $"Timed out waiting for: {what}");
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }
    }

    private async Task PairAsync(Action? whileCodeShown = null)
    {
        _viewModel.ShowComputerCommand.Execute(null);
        _computer.OpenPairing();
        await UntilAsync(() => _viewModel.Computer.HasNearby, "the computer in the nearby list");
        Assert.Equal("Desk PC", _viewModel.Computer.Nearby[0].Name);

        await _viewModel.Computer.Nearby[0].PairCommand.ExecuteAsync(null);
        await UntilAsync(() => _viewModel.Computer.ShowCode && _request is not null, "codes on both sides");
        Assert.Equal(_request!.Code, _viewModel.Computer.Code);
        Assert.Equal("Pairing with Desk PC", _viewModel.Computer.PairingTitle);
        whileCodeShown?.Invoke();

        var computerSide = _request.AcceptAsync();
        await _viewModel.Computer.ConfirmCommand.ExecuteAsync(null);
        Assert.True(await computerSide);
        await UntilAsync(() => _viewModel.Computer.IsOnline, "the phone to connect");
    }

    [AvaloniaFact]
    public async Task ListsTheEarbudsPairedWithThePhone()
    {
        await StartAsync();

        Assert.Equal(3, _viewModel.Devices.Count);
        Assert.True(_viewModel.ShowDeviceList);
        Assert.Equal("Samaat", _viewModel.Title);
    }

    [AvaloniaFact]
    public async Task DevicePage_ShowsBatteryNoiseAndEq()
    {
        await StartAsync();
        var buds = _viewModel.Devices.Single(d => d.Name == "Simulated Buds Pro");

        _viewModel.OpenCommand.Execute(buds);

        Assert.True(_viewModel.ShowDevice);
        Assert.True(_viewModel.CanGoBack);
        Assert.Equal("Simulated Buds Pro", _viewModel.Title);
        Assert.Equal(["Left bud", "Right bud", "Case"], buds.Battery.Select(b => b.Label));
        Assert.True(buds.HasNoise);
        Assert.Contains(buds.NoiseModes, m => m.Label == "Noise cancelling");
        Assert.True(buds.HasEq);
        Assert.Equal(4, buds.EqPresets.Count);
        Assert.True(_viewModel.GoBack());
        Assert.True(_viewModel.ShowDeviceList);
    }

    [AvaloniaFact]
    public async Task ChoosingANoiseMode_SetsItOnTheBuds()
    {
        await StartAsync();
        var buds = _viewModel.Devices.Single(d => d.Name == "Simulated Buds Pro");
        var transparency = buds.NoiseModes.Single(m => m.Label == "Transparency");

        await transparency.SelectCommand.ExecuteAsync(null);

        Assert.Equal(NoiseMode.Transparency, buds.Device.GetFeature<INoiseControlFeature>()!.Current.Mode);
        Assert.True(buds.NoiseModes.Single(m => m.Label == "Transparency").IsSelected);
    }

    [AvaloniaFact]
    public async Task ConnectOnThePhone_UsesThePhonesAudioLink()
    {
        await StartAsync();
        PhoneBuds.SetConnected(false);
        Dispatcher.UIThread.RunJobs();
        var buds = _viewModel.Devices.Single(d => d.Name == "Simulated Buds Pro");
        Assert.True(buds.ShowConnect);

        await buds.ConnectCommand.ExecuteAsync(null);

        Assert.True(buds.IsConnected);
        Assert.Equal("Connected to this phone", buds.ConnectionText);
    }

    [AvaloniaFact]
    public async Task NotPaired_DevicePageOffersPairing()
    {
        await StartAsync();
        var buds = _viewModel.Devices[0];

        Assert.True(buds.ShowPairComputer);
        Assert.False(buds.CanSendToComputer);
        buds.PairComputerCommand.Execute(null);
        Assert.True(_viewModel.IsComputer);
        Assert.True(_viewModel.Computer.ShowNearby);
        Assert.True(_viewModel.Computer.ShowSearching);
    }

    [AvaloniaFact]
    public async Task PairFromThePhone_ThenBringEarbudsFromTheComputerAndSendThemBack()
    {
        await StartAsync();
        PhoneBuds.SetConnected(false);
        Dispatcher.UIThread.RunJobs();
        await PairAsync();
        Assert.Equal("Desk PC", _viewModel.Computer.ComputerName);
        Assert.Equal("Paired with Desk PC.", _viewModel.Message);

        var buds = _viewModel.Devices.Single(d => d.Name == "Simulated Buds Pro");
        await UntilAsync(() => buds.CanBringHere, "Bring to this phone");
        Assert.Equal("Playing on Desk PC", buds.ComputerStateText);

        await buds.BringHereCommand.ExecuteAsync(null);
        await buds.PendingMove;

        Assert.False(buds.ResultIsError);
        Assert.Equal("Simulated Buds Pro moved to Simulated phone.", buds.ResultText);
        Assert.Equal(ConnectionState.Disconnected, ComputerBuds.Connection);
        Assert.Equal(ConnectionState.Connected, PhoneBuds.Connection);

        await UntilAsync(() => buds.CanSendToComputer, "Move to Desk PC");
        Assert.Equal("Move to Desk PC", buds.SendText);
        await buds.SendToComputerCommand.ExecuteAsync(null);
        await buds.PendingMove;

        Assert.Equal("Simulated Buds Pro moved to this computer.", buds.ResultText);
        Assert.Equal(ConnectionState.Connected, ComputerBuds.Connection);
        Assert.Equal(ConnectionState.Disconnected, PhoneBuds.Connection);
    }

    [AvaloniaFact]
    public async Task PhoneCantConnect_ComputerKeepsThem_AndThePhoneSaysWhy()
    {
        await StartAsync();
        PhoneBuds.SetConnected(false);
        Dispatcher.UIThread.RunJobs();
        await PairAsync();
        ((SimulatedPhoneAudio)_runtime.Audio).FailNextConnect = "You didn't pick the earbuds.";
        var buds = _viewModel.Devices.Single(d => d.Name == "Simulated Buds Pro");
        await UntilAsync(() => buds.CanBringHere, "Bring to this phone");

        await buds.BringHereCommand.ExecuteAsync(null);
        await buds.PendingMove;

        Assert.True(buds.ResultIsError);
        Assert.Contains("You didn't pick the earbuds.", buds.ResultText);
        Assert.Equal(ConnectionState.Connected, ComputerBuds.Connection);
    }

    [AvaloniaFact]
    public async Task ComputerDeclines_PhoneSaysSo()
    {
        await StartAsync();
        _viewModel.ShowComputerCommand.Execute(null);
        _computer.OpenPairing();
        await UntilAsync(() => _viewModel.Computer.HasNearby, "the computer in the nearby list");
        await _viewModel.Computer.Nearby[0].PairCommand.ExecuteAsync(null);
        await UntilAsync(() => _request is not null, "the computer's prompt");

        await _request!.DeclineAsync();

        await UntilAsync(() => _viewModel.Computer.HasPairingError, "the error on the phone");
        Assert.Contains("cancelled on Desk PC", _viewModel.Computer.PairingError);
        Assert.False(_viewModel.Computer.IsPaired);
    }

    [AvaloniaFact]
    public async Task Forget_GoesBackToPairing()
    {
        await StartAsync();
        await PairAsync();

        _viewModel.ShowComputerCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        // One tap only asks; Keep takes the question back.
        Tap("Forget this computer");
        Assert.True(_viewModel.Computer.IsPaired);
        Assert.Contains("Desk PC", _viewModel.Computer.ConfirmForgetText);
        Tap("Keep this computer");
        Assert.False(_viewModel.Computer.IsConfirmingForget);
        Assert.True(_viewModel.Computer.IsPaired);

        Tap("Forget this computer");
        Tap("Forget this computer and end the pairing");
        await UntilAsync(() => !_viewModel.Computer.IsPaired, "the pairing to end");
        Dispatcher.UIThread.RunJobs();

        Assert.False(_viewModel.Computer.IsPaired);
        Assert.True(_viewModel.Computer.ShowNearby);
    }

    /// <summary>Presses the one visible button with this name (or, without a name, this text).</summary>
    private void Tap(string name)
    {
        var button = _window.GetVisualDescendants().OfType<Button>()
            .Single(b => b.IsEffectivelyVisible && (AutomationProperties.GetName(b) ?? b.Content as string) == name);
        Assert.True(button.IsEffectivelyEnabled, name);
        button.Command!.Execute(button.CommandParameter);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>The computer can start a move too. When it fails, the phone used to show the reason with a success tick.</summary>
    [AvaloniaFact]
    public async Task MoveStartedOnTheComputer_ThatFails_ShowsAsAFailureHere()
    {
        await StartAsync();
        await PairAsync();
        var buds = _viewModel.Devices.Single(d => d.Name == "Simulated Buds Pro");
        await UntilAsync(() => buds.ShowTrack, "the picture of where the earbuds are");

        await _computer.MoveAsync(ComputerBuds, _computer.Phones[0].Id, HandoffDirection.ToPhone);
        await UntilAsync(() => buds.ShowSuccess && buds.TrackPosition == HandoffTrack.Phone, "the earbuds on the phone");

        ((SimulatedPcLinkFeature)ComputerBuds.GetFeature<IPcLinkFeature>()!).FailNextCommand = true;
        var result = await _computer.MoveAsync(ComputerBuds, _computer.Phones[0].Id, HandoffDirection.ToComputer);

        Assert.False(result.Succeeded);
        await UntilAsync(() => buds.ShowFailure, "the failure on the phone");
        Assert.False(buds.ShowSuccess);
        Assert.False(buds.ShowProgress);
        Assert.Contains("Couldn't connect", buds.ResultText);
        await UntilAsync(() => buds.TrackPosition == HandoffTrack.Phone, "the picture back on the phone");
    }

    [AvaloniaFact]
    public async Task BluetoothOff_ShowsBanner()
    {
        ((SimulatedPhoneAudio)_runtime.Audio).IsBluetoothOn = false;
        await StartAsync();

        Assert.True(_viewModel.HasBanner);
        Assert.Equal("Bluetooth is off", _viewModel.BannerText);
        await _viewModel.FixBannerCommand.ExecuteAsync(null);
        Assert.Equal(1, ((NoMobilePlatform)_runtime.Platform).SettingsOpened);
    }

    [AvaloniaFact]
    public async Task PermissionMissing_AsksOnStart_AndBannerOffersAllow()
    {
        var audio = (SimulatedPhoneAudio)_runtime.Audio;
        audio.Blocker = "Allow Samaat to find and connect to nearby devices.";
        await StartAsync();

        Assert.Equal(1, ((NoMobilePlatform)_runtime.Platform).PermissionRequests);
        Assert.Equal("Allow", _viewModel.BannerAction);
        audio.Blocker = null;
        await _viewModel.FixBannerCommand.ExecuteAsync(null);
        Assert.False(_viewModel.HasBanner);
    }

    /// <summary>Every visible button on a screen: at least 44×44 (WCAG 2.5.5) and named for screen readers (4.1.2).</summary>
    private void AssertButtonsAccessible(string screen)
    {
        for (var i = 0; i < 10; i++)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }

        var buttons = _window.GetVisualDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0)
            // The scrollbar's own arrows aren't controls of ours; Avalonia hides them for touch.
            .Where(b => !b.GetVisualAncestors().OfType<Avalonia.Controls.Primitives.ScrollBar>().Any())
            .ToList();
        Assert.NotEmpty(buttons);
        foreach (var button in buttons)
        {
            var name = AutomationProperties.GetName(button) is { Length: > 0 } n ? n
                : button.Content as string
                ?? button.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
            Assert.False(string.IsNullOrWhiteSpace(name), $"{screen}: a button has no accessible name");
            Assert.True(button.Bounds.Height >= 44 && button.Bounds.Width >= 44,
                $"{screen}: '{name}' is {button.Bounds.Width:0}×{button.Bounds.Height:0}, needs 44×44");
        }
    }

    [AvaloniaFact]
    public async Task EveryScreen_ButtonsAreBigEnoughAndNamed()
    {
        await StartAsync();
        PhoneBuds.SetConnected(false);
        _viewModel.ShowMessage("A message with its dismiss button");
        AssertButtonsAccessible("earbuds list");

        _viewModel.OpenCommand.Execute(_viewModel.Devices.Single(d => d.Name == "Simulated Buds Pro"));
        AssertButtonsAccessible("device page");

        _viewModel.ShowSettingsCommand.Execute(null);
        AssertButtonsAccessible("settings");

        _viewModel.ShowComputerCommand.Execute(null);
        _computer.OpenPairing();
        await UntilAsync(() => _viewModel.Computer.HasNearby, "the computer in the nearby list");
        AssertButtonsAccessible("pairing list");

        await PairAsync(() => AssertButtonsAccessible("pairing code"));
        AssertButtonsAccessible("paired computer");
    }

    /// <summary>One-sentence captions are labels, not paragraphs: no full stop (the desktop's unslop rule).</summary>
    [AvaloniaFact]
    public async Task Captions_EndWithoutAFullStop()
    {
        await StartAsync();
        var buds = _viewModel.Devices.Single(d => d.Name == "Simulated Buds Pro");
        var headset = _viewModel.Devices.Single(d => d.Name == "Simulated Headset");

        Assert.False(buds.BatteryReasonText!.EndsWith('.'), buds.BatteryReasonText);
        Assert.False(headset.BatteryReasonText!.EndsWith('.'), headset.BatteryReasonText);
        Assert.False(buds.ComputerStateText!.EndsWith('.'), buds.ComputerStateText);
        var markup = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "src", "Samaat.Mobile", "Views", "ComputerView.axaml"));
        Assert.DoesNotContain("tap Pair on both.\"", markup);
    }

    /// <summary>The sparkle reads as "AI magic"; Adaptive gets the desktop's sound-wave icon (unslop).</summary>
    [AvaloniaFact]
    public async Task NoiseModes_UseIconsThatNameWhatTheyDo()
    {
        await StartAsync();
        var buds = _viewModel.Devices.Single(d => d.Name == "Simulated Buds Pro");

        Assert.Equal("Icon.Adaptive", buds.NoiseModes.Single(m => m.Label == "Adaptive").IconKey);
        Assert.DoesNotContain(buds.NoiseModes, m => m.IconKey == "Icon.Sparkle");
    }

    [AvaloniaFact]
    public async Task LowBattery_IsShownInWords_NotJustColour()
    {
        await StartAsync();
        var lite = _viewModel.Devices.Single(d => d.Name == "Simulated Buds Lite");

        // The simulator's Buds Lite start with the right bud at 17 %.
        Assert.True(lite.SummaryIsLow);
        Assert.Equal("Right bud low · 17%", lite.AlertText);
        Assert.Contains(lite.Battery, c => c.IsLow && c.Meta.StartsWith("Low") && c.AccessibleText.Contains("low"));
    }

    [AvaloniaFact]
    public async Task WhileTheComputerHasThem_ConnectGivesWayToBringHere()
    {
        await StartAsync();
        PhoneBuds.SetConnected(false);
        await PairAsync();
        var buds = _viewModel.Devices.Single(d => d.Name == "Simulated Buds Pro");
        await UntilAsync(() => buds.CanBringHere, "Bring to this phone");

        Assert.True(buds.ComputerHasThem);
        Assert.False(buds.ShowConnect);
    }

    [AvaloniaFact]
    public async Task Artwork_UsesTheDesktopsLooksAndPhotos()
    {
        await StartAsync();
        var buds = _viewModel.Devices.Single(d => d.Name == "Simulated Buds Pro");

        // The simulator's name is close enough to a Galaxy Buds Pro, and it reports each bud: that model's pieces.
        Assert.True(buds.ShowArtworkParts);
        Assert.False(buds.ShowRing);
        Assert.Equal(["93", "81", "64"], buds.Pieces.Select(p => p.Value));

        // Without a picture they are drawn, each piece on its own.
        LookTests.Pick(buds, "Unknown · separate pieces");
        Assert.True(buds.ShowUnknownPieces);

        // "Change look" offers the desktop's menu, from the same devices/ folder.
        Assert.Equal(["Automatic", "Your own photo…", "Unknown · single", "Unknown · separate pieces", "Another model"], buds.LookOptions.Select(o => o.Label));

        // A model with part photos: left bud, right bud and case, each with its own level.
        LookTests.Pick(buds, "Another model", "Audionic", "Audionic ParadoX-E");
        Assert.True(buds.ShowArtworkParts);
        Assert.Equal(3, buds.Pieces.Count);
        Assert.All(buds.Pieces, piece => Assert.True(piece.Photo?.Size.Width > 0));
        Assert.Equal("audionic.paradox-e", _runtime.Looks.Get(buds.Device.Identity.Id));
        Assert.Equal(["Another model"], buds.LookOptions.Where(o => o.IsSelected).Select(o => o.Label)); // back at the first list

        // A headset: one photo inside the ring.
        var headset = _viewModel.Devices.Single(d => d.Name == "Simulated Headset");
        LookTests.Pick(headset, "Another model", "Microsoft", "Microsoft Modern Wireless Headset");
        Assert.True(headset.HasArtworkImage);
        Assert.True(headset.ShowRing);

        // Back to Automatic forgets the choice.
        buds.LookOptions.Single(o => o.Label == "Automatic").Select.Execute(null);
        Assert.Null(_runtime.Looks.Get(buds.Device.Identity.Id));
        Assert.Contains(buds.LookOptions, o => o.HasSwatch); // the Galaxy Buds Pro's colours
    }

    [AvaloniaFact]
    public async Task Header_ShowsTheFixedLogo()
    {
        await StartAsync();

        var logo = _window.GetVisualDescendants().OfType<Image>().Single(i => AutomationProperties.GetName(i) == "Samaat");
        Assert.Same(Samaat.UI.Logo.Image, logo.Source);
    }

    /// <summary>Set SAMAAT_SCREENSHOTS to save phone-sized screenshots (dark and light).</summary>
    [AvaloniaFact]
    public async Task RendersScreenshots()
    {
        var directory = Environment.GetEnvironmentVariable("SAMAAT_SCREENSHOTS");
        // Still pictures of finished screens: without this a frame can catch a page halfway in.
        _viewModel.Settings.ReduceMotion = true;

        void Capture(string name)
        {
            foreach (var (variant, suffix) in new[] { (ThemeVariant.Dark, ""), (ThemeVariant.Light, "-light") })
            {
                Application.Current!.RequestedThemeVariant = variant;
                for (var i = 0; i < 30; i++)
                {
                    AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                    Dispatcher.UIThread.RunJobs();
                }

                // On a busy machine the first frame can still be on its way.
                var frame = _window.CaptureRenderedFrame();
                for (var i = 0; i < 100 && frame is null; i++)
                {
                    Thread.Sleep(10);
                    frame = _window.CaptureRenderedFrame();
                }

                Assert.NotNull(frame);
                using var picture = frame; // the picture has to outlive the saving: that happens outside .NET's sight
                if (directory is not null)
                {
                    Directory.CreateDirectory(directory);
                    picture.Save(Path.Combine(directory, $"mobile-{name}{suffix}.png"));
                }
            }

            Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
        }

        // The model is built behind the page, and is on show once the turn button is.
        async Task TurnsAsync(DeviceItemViewModel device)
        {
            await device.PendingModel;
            Dispatcher.UIThread.RunJobs();
            if (device.CasePiece?.Solid is null)
            {
                return; // a computer too slow for it keeps the picture, as a slow phone does
            }

            await UntilAsync(() => _window.GetVisualDescendants().OfType<Turntable>().Any(t => t.CanTurn), "the 3D model");
            await Task.Delay(400); // it fades in over the picture
        }

        await _runtime.Registry.RefreshAsync();
        PhoneBuds.SetConnected(false); // from the start, so they're in their case without waiting for it
        await StartAsync();
        Capture("devices");

        _viewModel.ShowComputerCommand.Execute(null);
        _computer.OpenPairing();
        await UntilAsync(() => _viewModel.Computer.HasNearby, "the computer in the nearby list");
        Capture("computer-nearby");

        await PairAsync(() => Capture("computer-code"));
        _viewModel.DismissMessageCommand.Execute(null);
        Capture("computer-paired");
        Tap("Forget this computer");
        Capture("computer-forget");
        Tap("Keep this computer");
        _viewModel.ShowSettingsCommand.Execute(null);
        Capture("settings");

        var buds = _viewModel.Devices.Single(d => d.Name == "Simulated Buds Pro");
        _viewModel.OpenCommand.Execute(buds);
        await UntilAsync(() => buds.CanBringHere, "Bring to this phone");
        await TurnsAsync(buds);
        Capture("device");

        await buds.BringHereCommand.ExecuteAsync(null);
        await buds.PendingMove;
        await UntilAsync(() => buds.CanSendToComputer, "Move to Desk PC");
        Capture("device-moved");
        // The whole page at once, for the docs and for review.
        _window.Height = 2100;
        Capture("device-full");
        _window.Height = 892;

        // The desktop's artwork: a model with part photos, and a headset photo in the ring.
        LookTests.Pick(buds, "Another model", "Audionic", "Audionic ParadoX-E");
        await TurnsAsync(buds);
        Capture("device-artwork");
        buds.OpenLinkSheetCommand.Execute(null);
        Capture("device-disconnect");
        buds.CloseLinkSheet();
        var headset = _viewModel.Devices.Single(d => d.Name == "Simulated Headset");
        LookTests.Pick(headset, "Another model", "Microsoft", "Microsoft Modern Wireless Headset");
        _viewModel.OpenCommand.Execute(headset);
        Capture("device-photo");
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _window.Close();
        _viewModel.Dispose();
        await _runtime.DisposeAsync();
        await _computer.DisposeAsync();
        await _computerDevices.DisposeAsync();
    }
}
