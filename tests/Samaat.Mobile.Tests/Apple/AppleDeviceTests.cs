using Microsoft.Extensions.Time.Testing;
using Samaat.Core.Battery;
using Samaat.Core.Commands;
using Samaat.Core.Devices;
using Samaat.Core.Drivers;
using Samaat.Core.Equalizer;
using Samaat.Core.NoiseControl;
using Samaat.Core.Profiles;
using Samaat.Drivers;
using Samaat.Handoff.Discovery;
using Samaat.Handoff.Storage;
using Samaat.Mobile.Runtime;
using Samaat.Mobile.ViewModels;
using Samaat.Platform.Apple;
using Samaat.Protocols.Tests;
using Samaat.Transport;

namespace Samaat.Mobile.Tests.Apple;

/// <summary>The iPhone's device list over the shipped drivers and catalog, with fakes only where Apple's frameworks would be.</summary>
public sealed class AppleDeviceTests : IAsyncLifetime
{
    private const string Address = "AA:BB:CC:DD:EE:01";
    private static readonly RouteOutput Paradox = new(Address + "-tacl", "ParadoX-E");
    private static readonly Guid Jieli = BluetoothUuid.FromShort(0xAE00);
    private static readonly string Devices = Path.Combine(AppContext.BaseDirectory, "devices");

    private readonly FakeRoute _route = new();
    private readonly FakeRadio _radio = new();
    private readonly FakeTimeProvider _time = new(DateTimeOffset.Parse("2026-12-30T12:00:00Z"));
    private readonly AppleAudioLink _audio;
    private readonly AppleDeviceSource _source;

    public AppleDeviceTests()
    {
        _audio = new AppleAudioLink(_route, _radio, new FakePrompt(), new KnownEarbuds(null), _time);
        _source = new AppleDeviceSource(_audio, _radio, BuiltInDrivers.CreateRegistry(Devices));
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _source.DisposeAsync();
        _audio.Dispose();
    }

    private static BleSighting Heard(string name, int rssi = -50, bool connected = false, byte[]? data = null, string? id = null) =>
        new(id ?? Guid.NewGuid().ToString(), name, data, rssi, connected);

    /// <summary>The list as it is once the earbuds' own side was searched for.</summary>
    private async Task<IEarbudDevice> OpenedAsync()
    {
        await _source.DiscoverAsync();
        await _source.Opening;
        return Assert.Single(await _source.DiscoverAsync());
    }

    [Fact]
    public async Task TheParadoxE_GivesBatteryNoiseAndEq_OverBluetoothLowEnergy()
    {
        var buds = new FakeBuds();
        _radio.Add(Heard("ParadoX-E"), () => new FakeLink(buds.Gatt, Jieli));
        _route.Play(Paradox);

        var device = await OpenedAsync();

        Assert.Equal(SupportTier.Full, device.Identity.Tier);
        Assert.Equal(100, device.GetFeature<IBatteryFeature>()!.Current.Get(BatteryComponent.Left)?.Percent);
        Assert.Equal(7, device.GetFeature<IEqualizerFeature>()!.Presets.Count);
        var noise = device.GetFeature<INoiseControlFeature>()!;
        var set = await noise.SetModeAsync(NoiseMode.Transparency, CancellationToken.None);
        Assert.Equal(CommandStatus.Confirmed, set.Status);
        Assert.Equal(2, buds.Noise);

        // The catalog's model, so its photo shows.
        Assert.Equal("audionic.paradox-e", DeviceProfileDb.Load(Devices).Match(device.Identity)?.Id);
    }

    [Fact]
    public async Task UnknownJieliEarbuds_GetTheDriver_ButNoModelsName()
    {
        _radio.Add(Heard("Bazaar Buds 9"), () => new FakeLink(new FakeBuds().Gatt, Jieli));
        _route.Play(new RouteOutput("11:22:33:44:55:66-tacl", "Bazaar Buds 9"));

        var device = await OpenedAsync();

        Assert.Equal(SupportTier.Full, device.Identity.Tier);
        Assert.Null(DeviceProfileDb.Load(Devices).Match(device.Identity));
    }

    [Fact]
    public async Task ASoundcoreHeadset_SpeaksItsSerialProtocol_OverBluetoothLowEnergy()
    {
        // The state OpenSCQ30 records for the Life Q30: level 5 of 5, not charging.
        var service = Guid.Parse("011cf5da-0000-1000-8000-00805f9b34fb");
        var writes = new List<byte[]>();
        FakeGattCharacteristic notify = new(0x8888) { CanNotify = true };
        FakeGattCharacteristic write = new(0x7777)
        {
            OnWrite = data =>
            {
                writes.Add(data);
                byte[] body = [5, 0, .. new byte[68]];
                byte[] frame = [0x09, 0xFF, 0x00, 0x00, 0x01, 0x01, 0x01, (byte)(body.Length + 10), 0x00, .. body];
                notify.Notify([.. frame[..20]]);
                notify.Notify([.. frame[20..], (byte)frame.Sum(b => b)]);
                return true;
            },
        };
        _radio.Add(Heard("Soundcore Life Q30"), () => new FakeLink(new FakeGatt(new FakeGattService(service, write, notify)), service));
        _route.Play(new RouteOutput("E8:EE:CC:00:00:01-tacl", "Soundcore Life Q30"));

        var device = await OpenedAsync();

        Assert.Equal(SupportTier.Full, device.Identity.Tier);
        Assert.Equal(100, device.GetFeature<IBatteryFeature>()!.Current.SummaryPercent);
        Assert.NotEmpty(writes);
    }

    [Fact]
    public async Task EarbudsWithOnlyTheStandardBattery_ShowIt()
    {
        var battery = BluetoothUuid.FromShort(0x180F);
        _radio.Add(Heard("Plain Buds"), () => new FakeLink(new FakeGatt(new FakeGattService(battery, new FakeGattCharacteristic(0x2A19) { Value = [64] })), battery));
        _route.Play(new RouteOutput("11:22:33:44:55:66-tacl", "Plain Buds"));

        var device = await OpenedAsync();

        Assert.Equal(SupportTier.Standard, device.Identity.Tier);
        Assert.Equal(64, device.GetFeature<IBatteryFeature>()!.Current.SummaryPercent);
    }

    [Theory]
    [InlineData("Galaxy Buds2 Pro")]
    [InlineData("WH-1000XM4")]
    [InlineData("CMF Buds")]
    [InlineData("Bose QC Headphones")]
    public async Task ModelsThatNeedClassicBluetooth_StayBasic_AndTheirConnectionIsLetGo(string name)
    {
        var other = Guid.NewGuid();
        var link = new FakeLink(new FakeGatt(), other);
        _radio.Add(Heard(name), () => link);
        _route.Play(new RouteOutput("11:22:33:44:55:66-tacl", name));

        var device = await OpenedAsync();

        Assert.Equal(SupportTier.Basic, device.Identity.Tier);
        Assert.Null(device.GetFeature<IBatteryFeature>());
        Assert.Null(device.GetFeature<INoiseControlFeature>());
        Assert.True(link.IsDisposed);
    }

    [Fact]
    public async Task TheListShowsAtOnce_WhileTheSearchRuns()
    {
        _radio.Add(Heard("ParadoX-E"), () => new FakeLink(new FakeBuds().Gatt, Jieli));
        _route.Play(Paradox);

        var first = Assert.Single(await _source.DiscoverAsync());

        Assert.Equal(ConnectionState.Connected, first.Connection);
        Assert.Equal("Waiting for a reading", BatterySummary.From(first.GetFeature<IBatteryFeature>()!.Current, true, new BatteryAlertPolicy()).Caption);
        await _source.Opening;
    }

    [Fact]
    public async Task ASearchThatFoundNothing_IsNotRepeatedByItself()
    {
        await using var source = new AppleDeviceSource(_audio, _radio, BuiltInDrivers.CreateRegistry(Devices), _time);
        _route.Play(Paradox);
        var refreshes = 0;
        source.DevicesChanged += (_, _) => refreshes++;

        await source.DiscoverAsync();
        await source.Opening;
        await source.DiscoverAsync(); // what the registry does after DevicesChanged
        await source.DiscoverAsync();
        Assert.Equal((1, 1), (_radio.Looks, refreshes));

        _time.Advance(AppleDeviceSource.LookAgain);
        await source.DiscoverAsync(); // Refresh, pressed later
        await source.Opening;
        Assert.Equal(2, _radio.Looks);
    }

    [Fact]
    public async Task EarbudsThatComeBack_AreOpenedAgain()
    {
        _radio.Add(Heard("ParadoX-E"), () => new FakeLink(new FakeBuds().Gatt, Jieli));
        _route.Play(Paradox);
        var first = await OpenedAsync();

        _route.Play();
        Assert.Equal(ConnectionState.Disconnected, first.Connection);
        _route.Play(Paradox);
        // The old connection is still open here, so it is kept; once it drops, a new one is made.
        Assert.Same(first, Assert.Single(await _source.DiscoverAsync()));
    }

    [Fact]
    public async Task ADroppedLink_IsOpenedAgain_WhileTheEarbudsStillPlay()
    {
        var links = new List<FakeLink>();
        _radio.Add(Heard("ParadoX-E"), () =>
        {
            links.Add(new FakeLink(new FakeBuds().Gatt, Jieli));
            return links[^1];
        });
        _route.Play(Paradox);
        var first = await OpenedAsync();
        var asked = 0;
        _source.DevicesChanged += (_, _) => asked++;

        links[0].Drop();
        Assert.Equal(1, asked);
        var again = await OpenedAsync();

        Assert.NotSame(first, again);
        Assert.Equal(2, links.Count);
        Assert.Equal(SupportTier.Full, again.Identity.Tier);
    }

    [Fact]
    public async Task AFailedSearch_LeavesTheEarbudsListed()
    {
        _radio.FailLook = new InvalidOperationException("radio reset");
        _route.Play(Paradox);

        var device = await OpenedAsync();

        Assert.Equal("ParadoX-E", device.Identity.Name);
        Assert.Equal(SupportTier.Basic, device.Identity.Tier);
    }

    [Fact]
    public async Task WithoutBluetoothAllowed_NothingIsSearched()
    {
        _radio.Set(on: true, blocker: "Not allowed");
        _route.Play(Paradox);

        await OpenedAsync();

        Assert.Equal(0, _radio.Looks);
    }

    [Fact]
    public void TheEarbudsOwnAddress_BeatsAName()
    {
        var right = Heard("Something else", -90, data: [0xD6, 0x05, 0x01, 0xEE, 0xDD, 0xCC, 0xBB, 0xAA, 0x64]);

        Assert.Same(right, BleMatcher.Pick("ParadoX-E", Address, [Heard("ParadoX-E", -30), right]));
    }

    [Fact]
    public void ANeighboursIdenticalEarbuds_AreNotTaken()
    {
        Assert.Null(BleMatcher.Pick("ParadoX-E", Address, [Heard("ParadoX-E", -50), Heard("ParadoX-E", -55)]));

        var worn = Heard("ParadoX-E", -40);
        Assert.Same(worn, BleMatcher.Pick("ParadoX-E", Address, [Heard("ParadoX-E", -80), worn]));

        var connected = Heard("ParadoX-E", -70, connected: true);
        Assert.Same(connected, BleMatcher.Pick("ParadoX-E", Address, [Heard("ParadoX-E", -40), connected]));
    }

    [Theory]
    [InlineData("realme Buds T200 Lite", "realme Buds T200 Lite(BLE)")]
    [InlineData("Life Q30", "LE_Life Q30")]
    [InlineData("Life Q30", "life q30 ")]
    public void ANameWithABluetoothLowEnergyMark_IsTheSameEarbuds(string name, string heard) =>
        Assert.NotNull(BleMatcher.Pick(name, null, [Heard(heard)]));

    [Theory]
    [InlineData("Life Q30", "Life Q35")]
    [InlineData("Buds", "Buds Pro")]
    [InlineData("", "")]
    public void AnotherName_IsAnotherDevice(string name, string heard) => Assert.Null(BleMatcher.Pick(name, null, [Heard(heard)]));

    [Theory]
    [InlineData("01D6050A000100", 0x05D6, 0x000A)]
    [InlineData("03D6050A000100", null, null)]
    [InlineData("01D6", null, null)]
    public void ThePnpId_IsReadLittleEndian(string hex, int? vendor, int? product)
    {
        var id = PnpId.Parse(Convert.FromHexString(hex));

        Assert.Equal((vendor, product), (id?.Vendor, id?.Product));
    }

    /// <summary>The driver answers seconds after the list shows; the page someone opened meanwhile must not close.</summary>
    [Fact]
    public async Task TheOpenPage_StaysOpen_WhenTheEarbudsOwnSideAnswers()
    {
        _radio.Add(Heard("ParadoX-E"), () => new FakeLink(new FakeBuds().Gatt, Jieli));
        _route.Play(Paradox);
        await using var runtime = new MobileRuntime([_source], _audio, new PeerStore(null), "iPhone", new InMemoryBeaconBus().CreateListener(),
            new NoMobilePlatform { Words = PhoneWording.IPhone }, profiles: DeviceProfileDb.Load(Devices));
        using var main = new MainViewModel(runtime, a => a());
        var found = new TaskCompletionSource();
        _radio.Searching = found.Task;
        await runtime.Registry.RefreshAsync();
        main.OpenCommand.Execute(Assert.Single(main.Devices));
        Assert.False(main.SelectedDevice!.HasNoise);
        var done = new TaskCompletionSource();
        runtime.Registry.DevicesChanged += (_, _) => done.TrySetResult();

        found.SetResult();
        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Same(main.Devices[0], main.SelectedDevice);
        Assert.True(main.ShowDevice);
        Assert.True(main.SelectedDevice!.HasNoise);
    }

    [Fact]
    public void TheIphonesSentences_ReachTheScreen()
    {
        var words = PhoneWording.IPhone;
        using var main = new MainViewModel(Simulation.SimulatedMobile.Create(platform: new NoMobilePlatform { Words = words }), a => a());

        Assert.Equal(words.NoEarbuds, main.EmptyText);
        Assert.Equal(words.NotificationsOff, main.Settings.NotificationsDeniedText);
        Assert.Equal(words.Moving, main.Computer.MovingText);
        Assert.Equal(words.NoBattery, BatterySummary.From(null, true, new BatteryAlertPolicy(), words.NoBattery).Caption);
        Assert.Equal(words.EarbudSteps, main.EmptySteps);
        Assert.All(new[] { words.NoEarbuds, words.OpenSettings, words.MovingIsFor, words.NoBattery, words.NoNoiseControl, words.NotificationsOff, words.Moving },
            text => Assert.DoesNotContain("Android", text, StringComparison.Ordinal));

        // The Computer page and Help promise only what an iPhone can do: no link over Bluetooth, no list of paired earbuds, no swipe to connect.
        Assert.Equal("Both on the same Wi-Fi", main.Computer.NearText);
        Assert.NotEmpty(main.Help.Topics);
        Assert.Contains(main.Help.Topics, t => t.Answer.Contains("while Samaat is open", StringComparison.Ordinal));
        Assert.DoesNotContain(main.Help.Topics, t => t.Answer.Contains("swipe", StringComparison.OrdinalIgnoreCase) || t.Answer.Contains("your phone's Bluetooth", StringComparison.Ordinal));
        Assert.Equal(main.Help.Topics.Count, main.Help.Topics.Select(t => t.Question).Distinct().Count());
    }
}
