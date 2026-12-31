using Samaat.Core.Battery;
using Samaat.Core.Devices;
using Samaat.Core.NoiseControl;
using Samaat.Drivers;
using Samaat.Platform.Apple;

namespace Samaat.Mobile.Tests.Apple;

/// <summary>
/// Drivers written for a serial port, run over Bluetooth Low Energy as an iPhone has to. The answers are the ones the
/// drivers' own tests hold (other projects' captures); only the way they travel is new.
/// </summary>
public sealed class SerialOverBleTests : IAsyncLifetime
{
    private static readonly Guid OppoService = Guid.Parse("0000079a-d102-11e1-9b23-00025b00a5a5");
    private static readonly Guid GaiaService = Guid.Parse("00001100-d102-11e1-9b23-00025b00a5a5");
    private static readonly Guid BoseService = Guid.Parse("0000febe-0000-1000-8000-00805f9b34fb");

    private readonly FakeRoute _route = new();
    private readonly FakeRadio _radio = new();
    private readonly List<byte[]> _written = [];
    private readonly AppleAudioLink _audio;
    private readonly AppleDeviceSource _source;

    public SerialOverBleTests()
    {
        _audio = new AppleAudioLink(_route, _radio, new FakePrompt(), new KnownEarbuds(null));
        _source = new AppleDeviceSource(_audio, _radio, BuiltInDrivers.CreateRegistry(Path.Combine(AppContext.BaseDirectory, "devices")));
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _source.DisposeAsync();
        _audio.Dispose();
    }

    private static byte[] Hex(string hex) => Convert.FromHexString(hex.Replace(" ", "", StringComparison.Ordinal));

    private static BleSighting Heard(string id, string name) => new(id, name, null, -50, IsConnected: true);

    /// <summary>Earbuds with one service that answers each write with some notifications.</summary>
    private FakeLink Answering(Guid service, string write, string notify, Func<byte[], IEnumerable<byte[]>> answer)
    {
        FakeGattCharacteristic? listening = null;
        bool OnWrite(byte[] data)
        {
            _written.Add(data);
            foreach (var part in answer(data))
            {
                listening!.Notify(part);
            }

            return true;
        }

        var writing = new FakeGattCharacteristic(Guid.Parse(write)) { OnWrite = OnWrite, CanNotify = write == notify };
        listening = write == notify ? writing : new FakeGattCharacteristic(Guid.Parse(notify)) { CanNotify = true };
        return new FakeLink(new FakeGatt(new FakeGattService(service, writing, listening)), service);
    }

    private async Task<IEarbudDevice> OpenedAsync(string name)
    {
        _route.Play(new RouteOutput("11:22:33:44:55:66-tacl", name));
        await _source.DiscoverAsync();
        await _source.Opening.WaitAsync(TimeSpan.FromSeconds(20));
        return Assert.Single(await _source.DiscoverAsync());
    }

    private static int?[] Levels(IEarbudDevice device)
    {
        var state = device.GetFeature<IBatteryFeature>()!.Current;
        return [state.Get(BatteryComponent.Left)?.Percent, state.Get(BatteryComponent.Right)?.Percent, state.Get(BatteryComponent.Case)?.Percent];
    }

    /// <summary>AA, length, 0, 0, command, sequence, length, payload: answered as a OnePlus Buds 4 does.</summary>
    private static IEnumerable<byte[]> OnePlus(byte[] asked)
    {
        byte[]? payload = (asked[4], asked[5]) switch
        {
            (0x00, 0x01) => Hex("00 FF 77 5A EA 67 0E 20 07"),
            (0x06, 0x01) => [0, 3, 1, 0x64, 2, 0x64, 3, 0x50],
            (0x0C, 0x01) => [0, 1, 1, 0x08, 0x00],
            _ => null,
        };
        if (payload is not null)
        {
            yield return [0xAA, (byte)(payload.Length + 7), 0, 0, asked[4], (byte)(asked[5] | 0x80), asked[6], (byte)payload.Length, 0, .. payload];
        }
    }

    [Fact]
    public async Task OnePlusEarbuds_ShowBatteryAndNoiseMode()
    {
        _radio.Add(Heard("one", "OnePlus Buds 4"), () => Answering(OppoService, "0100079a-d102-11e1-9b23-00025b00a5a5", "0200079a-d102-11e1-9b23-00025b00a5a5", OnePlus));

        var device = await OpenedAsync("OnePlus Buds 4");

        Assert.Equal(SupportTier.Full, device.Identity.Tier);
        Assert.Equal([100, 100, 80], Levels(device));
        Assert.NotNull(device.GetFeature<INoiseControlFeature>());
    }

    [Fact]
    public async Task EarbudsThatShowTwoDevices_AreTriedUntilOneHasTheControls()
    {
        var other = Guid.NewGuid();
        var empty = new FakeLink(new FakeGatt(), other);
        _radio.Add(Heard("first", "OnePlus Buds 4"), () => empty);
        _radio.Add(Heard("second", "OnePlus Buds 4"), () => Answering(OppoService, "0100079a-d102-11e1-9b23-00025b00a5a5", "0200079a-d102-11e1-9b23-00025b00a5a5", OnePlus));

        var device = await OpenedAsync("OnePlus Buds 4");

        Assert.Equal([100, 100, 80], Levels(device));
        Assert.True(empty.IsDisposed);
        Assert.Equal(2, _radio.Connects);
    }

    [Fact]
    public async Task SoundpeatsEarbuds_AreAskedWithoutTheSerialHeader()
    {
        // The H3's recorded answers (PairFree), as they look without the header.
        var script = new Dictionary<string, string>
        {
            ["000A0306"] = "00 0A 83 06 00 64", ["000A0307"] = "00 0A 83 07 00 64", ["000A0323"] = "00 0A 83 23 00 2F", ["000A0310"] = "00 0A 83 10 00 00",
        };
        _radio.Add(Heard("h3", "SOUNDPEATS H3"), () => Answering(GaiaService, "00001101-d102-11e1-9b23-00025b00a5a5", "00001102-d102-11e1-9b23-00025b00a5a5",
            asked => script.TryGetValue(Convert.ToHexString(asked), out var reply) ? [Hex(reply)] : []));

        var device = await OpenedAsync("SOUNDPEATS H3");

        Assert.Equal([100, 100, 47], Levels(device));
        Assert.Equal(NoiseMode.Off, device.GetFeature<INoiseControlFeature>()!.Current.Mode);
        Assert.All(_written, w => Assert.NotEqual(0xFF, w[0]));
    }

    [Fact]
    public async Task BoseHeadphones_AreAskedInNumberedParts()
    {
        // The battery reply Samaat recorded from QC Headphones: 20 %.
        const string Secure = "c65b8f2f-aee2-4c89-b758-bc4892d6f2d8";
        _radio.Add(Heard("qc", "Bose QC Headphones"), () => Answering(BoseService, Secure, Secure,
            asked => asked is [0x00, 0x02, 0x02, ..] ? [[0x10, 0x02, 0x02, 0x03, 0x04, 0x14], [0x11, 0xFF, 0xFF, 0x00]] : []));

        var device = await OpenedAsync("Bose QC Headphones");

        Assert.Equal(20, device.GetFeature<IBatteryFeature>()!.Current.SummaryPercent);
        Assert.All(_written, w => Assert.Equal(0, w[0]));
    }

    [Fact]
    public async Task JblEarbuds_AreFoundByTheirOtherName_AndTheirNoiseModeChanges()
    {
        // The levels are jbl-on-mac's recording of Tune Buds; the noise frames are the driver's own.
        byte on = 0;
        _radio.Add(new BleSighting("jbl", "JBL TUNE BUDS-LE", null, -50, IsConnected: false), () => Answering(Guid.Parse("65786365-6c70-6f69-6e74-2e636f6d0000"),
            "65786365-6c70-6f69-6e74-2e636f6d0002", "65786365-6c70-6f69-6e74-2e636f6d0001", asked =>
            {
                if (asked is [0xAA, 0x91, 0x07, ..])
                {
                    on = asked[5];
                }

                return asked switch
                {
                    [0xAA, 0x25, ..] => [Hex("AA 25 0D 01 FF 00 FF 50 00 46 FF FF 27 10 86 01")],
                    [0xAA, 0x91, ..] => [[0xAA, 0x91, 0x07, 0x12, 0x01, on, 0x02, 0x00, 0x03, 0x00]],
                    _ => [],
                };
            }));

        var device = await OpenedAsync("JBL TUNE BUDS");

        Assert.Equal([null, 80, 70], Levels(device));
        var noise = device.GetFeature<INoiseControlFeature>()!;
        Assert.Equal(NoiseMode.Off, noise.Current.Mode);
        Assert.True((await noise.SetModeAsync(NoiseMode.NoiseCancelling)).Succeeded);
        Assert.Equal(NoiseMode.NoiseCancelling, noise.Current.Mode);
    }

    [Fact]
    public void BoseParts_JoinBackIntoTheMessage_AndALostPartDropsItAlone()
    {
        byte[] message = [.. Enumerable.Range(0, 50).Select(i => (byte)i)];
        var parts = new BoseWire().Split(message).Select(p => p.ToArray()).ToList();
        Assert.Equal([0x20, 0x21, 0x22], parts.Select(p => p[0]));
        Assert.All(parts, p => Assert.True(p.Length <= 20));

        var wire = new BoseWire();
        Assert.Null(wire.Join(parts[0]));
        Assert.Null(wire.Join(parts[1]));
        Assert.Equal(message, wire.Join(parts[2]));

        Assert.Null(wire.Join(parts[0]));
        Assert.Null(wire.Join(parts[2])); // the middle one went missing
        Assert.Equal([7], wire.Join([0x00, 7])!);
        Assert.Null(wire.Join([]));
        Assert.Throws<IOException>(() => new BoseWire().Split(new byte[400]));
    }

    [Fact]
    public void GaiaMessages_LoseTheirHeader_AndGetItBack()
    {
        var wire = new GaiaWire();
        Assert.Equal(Hex("00 1D 1A 01 01 02 03"), Assert.Single(wire.Split(Hex("FF 04 02 00 03 00 1D 1A 01 01 02 03"))).ToArray());
        Assert.Equal(Hex("FF 03 00 02 00 0A 83 06 00 64"), wire.Join(Hex("00 0A 83 06 00 64")));
        Assert.Equal(Hex("FF 04 00 00 00 0A 83 06"), wire.Join(Hex("FF 04 00 00 00 0A 83 06"))); // sent whole
    }
}
