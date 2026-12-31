using System.Buffers.Binary;
using Samaat.Core.Battery;
using Samaat.Core.Bluetooth;
using Samaat.Core.Capabilities;
using Samaat.Core.Devices;
using Samaat.Core.Diagnostics;
using Samaat.Core.Drivers;
using Samaat.Protocols.Standard;
using Samaat.Transport;

namespace Samaat.Platform.Apple;

/// <summary>
/// The iPhone's earbuds as Samaat devices. The list comes from the audio output at once; the earbuds' own Bluetooth Low
/// Energy side is found and opened behind it, and the device is replaced when that gave something. Unverified on hardware.
/// </summary>
public sealed class AppleDeviceSource : IDeviceSource
{
    private const string Log = "iPhone earbuds";
    private const int MostTries = 3;

    internal static readonly TimeSpan LookTime = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan OpenBudget = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan BatteryBudget = TimeSpan.FromSeconds(4);

    /// <summary>After a search that found nothing, Refresh searches again only this much later.</summary>
    internal static readonly TimeSpan LookAgain = TimeSpan.FromSeconds(15);

    // Jieli's control service. Its earbuds speak this driver whatever their name, but the catalog knows them by vendor ID,
    // which many don't publish over Bluetooth Low Energy.
    private static readonly Guid JieliService = BluetoothUuid.FromShort(0xAE00);
    private const ushort JieliVendor = 0x05D6;

    private readonly AppleAudioLink _audio;
    private readonly IBleRadio _radio;
    private readonly DriverRegistry _registry;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, AppleEarbudDevice> _devices = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly CancellationTokenSource _disposed = new();
    private HashSet<string> _connected = new(StringComparer.Ordinal);

    public AppleDeviceSource(AppleAudioLink audio, IBleRadio radio, DriverRegistry registry, TimeProvider? time = null)
    {
        _audio = audio;
        _radio = radio;
        _registry = registry;
        _time = time ?? TimeProvider.System;
        _audio.Changed += OnAudioChanged;
    }

    public string Name => "iPhone Bluetooth";

    /// <summary>The last search for the earbuds' own side, for tests to wait on.</summary>
    internal Task Opening { get; private set; } = Task.CompletedTask;

    public event EventHandler? DevicesChanged;

    public async Task<IReadOnlyList<IEarbudDevice>> DiscoverAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var earbuds = _audio.Earbuds;
            foreach (var gone in _devices.Keys.Except(earbuds.Select(e => e.Id)).ToList())
            {
                await _devices[gone].DisposeAsync();
                _devices.Remove(gone);
            }

            foreach (var earbud in earbuds)
            {
                if (_devices.TryGetValue(earbud.Id, out var existing))
                {
                    // Not connected: nothing to open. Open and answering, being opened now, or searched for a moment ago: leave it.
                    if (!earbud.Connected || existing.IsOpen || existing.IsOpening
                        || (existing.LookedAt is { } looked && _time.GetElapsedTime(looked) < LookAgain))
                    {
                        continue;
                    }

                    await existing.DisposeAsync();
                }

                var look = earbud.Connected && _radio.Blocker is null && _radio.IsOn;
                var device = Basic(earbud, look);
                _devices[earbud.Id] = device;
                if (look)
                {
                    Opening = SamaatLog.Guard(Log, $"Opening {earbud.Name}", () => OpenAsync(earbud, device));
                }
            }

            _connected = [.. earbuds.Where(e => e.Connected).Select(e => e.Id)];
            return [.. earbuds.Select(e => _devices[e.Id])];
        }
        finally
        {
            _lock.Release();
        }
    }

    private AppleEarbudDevice Basic(AppleEarbud earbud, bool opening)
    {
        var signals = new DeviceSignals(earbud.Name);
        List<IFeature> features = [new DeviceDiagnostics(signals, _registry.Resolve(signals))];
        if (opening || !earbud.Connected)
        {
            features.Add(new WaitingBattery()); // "waiting" or "connect the earbuds", not "reports no level", until Samaat has looked
        }

        return new AppleEarbudDevice(Identity(earbud, SupportTier.Basic, null, null), _audio, features, null) { IsOpening = opening };
    }

    /// <summary>Finds and opens the earbuds' own side, then puts the finished device in the list.</summary>
    private async Task OpenAsync(AppleEarbud earbud, AppleEarbudDevice placeholder)
    {
        AppleEarbudDevice opened;
        try
        {
            opened = await FindAsync(earbud, _disposed.Token) ?? await BuildAsync(earbud, null, _disposed.Token);
        }
        catch (OperationCanceledException) when (_disposed.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            SamaatLog.Info(Log, $"{earbud.Name}: their Bluetooth Low Energy side didn't open", ex);
            opened = await BuildAsync(earbud, null, CancellationToken.None);
        }

        await _lock.WaitAsync();
        try
        {
            placeholder.IsOpening = false;
            if (!_devices.TryGetValue(earbud.Id, out var current) || current != placeholder)
            {
                await opened.DisposeAsync(); // forgotten or replaced meanwhile
                return;
            }

            opened.LookedAt = _time.GetTimestamp();
            opened.LinkLost += OnLinkLost;
            _devices[earbud.Id] = opened;
            await placeholder.DisposeAsync();
        }
        finally
        {
            _lock.Release();
        }

        DevicesChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Looks for the earbuds' own side and opens it: first what is surely theirs at once, then everything heard in the full time.</summary>
    private async Task<AppleEarbudDevice?> FindAsync(AppleEarbud earbud, CancellationToken ct)
    {
        var tried = new HashSet<string>(StringComparer.Ordinal);
        AppleEarbudDevice? plain = null;
        foreach (var hurry in new[] { true, false })
        {
            var stoppedEarly = false;
            var heard = await _radio.LookAsync(LookTime, s => stoppedEarly = hurry && BleMatcher.IsCertain(earbud.Name, earbud.Address, s), ct);
            var candidates = BleMatcher.Candidates(earbud.Name, earbud.Address, heard).Where(c => tried.Add(c.Id)).Take(MostTries).ToList();
            SamaatLog.Info(Log, $"{earbud.Name}: {candidates.Count} of {heard.Count} Bluetooth Low Energy devices are theirs");
            foreach (var candidate in candidates)
            {
                if (await _radio.ConnectAsync(candidate.Id, ct) is not { } link)
                {
                    continue;
                }

                AppleEarbudDevice device;
                try
                {
                    device = await BuildAsync(earbud, link, ct);
                }
                catch
                {
                    link.Dispose();
                    throw;
                }

                if (device.Identity.Tier != SupportTier.Basic)
                {
                    await DisposeAsync(plain);
                    return device;
                }

                await DisposeAsync(plain);
                plain = device; // it said something about itself, which Diagnostics shows
            }

            if (!stoppedEarly)
            {
                break;
            }
        }

        return plain;
    }

    private static ValueTask DisposeAsync(AppleEarbudDevice? device) => device?.DisposeAsync() ?? ValueTask.CompletedTask;

    private async Task<AppleEarbudDevice> BuildAsync(AppleEarbud earbud, IBleLink? link, CancellationToken ct)
    {
        var services = link?.ServiceUuids ?? new HashSet<Guid>();
        var pnp = link is null ? null : await PnpId.ReadAsync(link, ct);
        var signals = new DeviceSignals(earbud.Name, VendorId: pnp?.Vendor, ProductId: pnp?.Product, ServiceUuids: services);
        var resolution = Resolve(signals, out var resolvedBy);
        var features = new List<IFeature> { new DeviceDiagnostics(signals, resolution) };
        var tier = SupportTier.Basic;

        if (link is not null && resolution is { Kind: DriverResolutionKind.Driver, Driver: { } driver, Entry: { } entry })
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
            budget.CancelAfter(driver.OpenBudget ?? OpenBudget);
            try
            {
                var opened = await driver.OpenAsync(new DriverContext(resolvedBy, entry, new AppleTransports(link), _time), budget.Token);
                features.AddRange(opened);
                tier = opened.Count > 0 ? SupportTier.Full : tier;
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException && !ct.IsCancellationRequested)
            {
                SamaatLog.Info(Log, $"{earbud.Name}: the {driver.DisplayName} driver gave nothing in time", ex);
            }
        }

        if (link is not null && !features.OfType<IBatteryFeature>().Any())
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
            budget.CancelAfter(BatteryBudget);
            try
            {
                if (await GattBatteryFeature.CreateAsync(link, _time, budget.Token) is { } battery)
                {
                    features.Add(battery);
                    tier = tier == SupportTier.Basic ? SupportTier.Standard : tier;
                }
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException && !ct.IsCancellationRequested)
            {
                // No battery service, or it didn't answer.
            }
        }

        if (tier == SupportTier.Basic)
        {
            link?.Dispose(); // nothing here for Samaat: don't hold a connection the earbuds' own app may want
            link = null;
        }

        return new AppleEarbudDevice(Identity(earbud, tier, resolvedBy, services), _audio, features, link);
    }

    /// <summary>
    /// The catalog's answer for what the earbuds said. Some models are listed by vendor and product number too, which few
    /// earbuds say over Bluetooth Low Energy. When they didn't, but have a vendor's control service, a model with their exact
    /// name is taken; and Jieli's service alone is enough for Jieli's driver.
    /// </summary>
    private DriverResolution Resolve(DeviceSignals signals, out DeviceSignals resolvedBy)
    {
        resolvedBy = signals;
        var resolution = _registry.Resolve(signals);
        var isJieli = signals.Services.Contains(JieliService);
        if (resolution.Entry is { Generic: false } || signals.VendorId is not null || !(isJieli || signals.Services.Any(GattSerialPort.IsKnown)))
        {
            return resolution;
        }

        foreach (var match in _registry.Catalog.Entries.Where(e => e is { Generic: false, Match: { NamePattern: not null, VendorId: not null } }).Select(e => e.Match))
        {
            var named = signals with { VendorId = match.VendorId, ProductId = match.ProductId };
            if (match.Score(named) is not null)
            {
                resolvedBy = named;
                return _registry.Resolve(named);
            }
        }

        if (!isJieli)
        {
            return resolution;
        }

        resolvedBy = signals with { VendorId = JieliVendor };
        return _registry.Resolve(resolvedBy);
    }

    private static DeviceIdentity Identity(AppleEarbud earbud, SupportTier tier, DeviceSignals? signals, IReadOnlySet<Guid>? services) =>
        new(earbud.Id, earbud.Name, Tier: tier, Details: new DeviceDetails
        {
            Address = earbud.Address,
            VendorId = signals?.VendorId,
            ProductId = signals?.ProductId,
            ServiceUuids = [.. services ?? new HashSet<Guid>()],
            Services = BluetoothServices.Labels(services ?? new HashSet<Guid>()),
        });

    /// <summary>The earbuds' own side closed while they still play here (iOS paused Samaat, or they moved out of reach): open it again.</summary>
    private void OnLinkLost(object? sender, EventArgs e)
    {
        if (sender is AppleEarbudDevice { Connection: ConnectionState.Connected })
        {
            DevicesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnAudioChanged(object? sender, EventArgs e)
    {
        var earbuds = _audio.Earbuds;
        var connected = earbuds.Where(x => x.Connected).Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
        var arrived = connected.Except(_connected).Any();
        _connected = connected;
        // A disconnect changes the device itself (ConnectionChanged); only new earbuds or a return need the list again.
        if (arrived || earbuds.Any(x => !_devices.ContainsKey(x.Id)))
        {
            DevicesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _audio.Changed -= OnAudioChanged;
        await _disposed.CancelAsync();
        await Opening.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        foreach (var device in _devices.Values)
        {
            await device.DisposeAsync();
        }

        _devices.Clear();
    }

    /// <summary>A battery Samaat hasn't been able to ask for yet.</summary>
    private sealed class WaitingBattery : IBatteryFeature
    {
        public IReadOnlySet<BatteryComponent> Components { get; } = new HashSet<BatteryComponent>();

        public bool ComponentsAreExhaustive => false;

        public CapabilitySource Source => CapabilitySource.StandardService;

        public Verification Verification => Verification.Unverified;

        public BatteryState Current => BatteryState.Empty;

        public event EventHandler<BatteryState>? Changed
        {
            add { }
            remove { }
        }

        public Task RefreshAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}

/// <summary>The PnP ID (0x2A50) from the Device Information service: the vendor and product numbers iOS doesn't pass on.</summary>
internal sealed record PnpId(ushort Vendor, ushort Product)
{
    private static readonly Guid Service = BluetoothUuid.FromShort(0x180A);
    private static readonly Guid Characteristic = BluetoothUuid.FromShort(0x2A50);

    public static async Task<PnpId?> ReadAsync(IBleLink link, CancellationToken ct)
    {
        if (!link.ServiceUuids.Contains(Service) || (await link.GetServicesAsync(Service, ct)).FirstOrDefault() is not { } service)
        {
            return null;
        }

        var characteristic = (await service.GetCharacteristicsAsync(Characteristic, ct)).FirstOrDefault(c => c.CanRead);
        return characteristic is null ? null : Parse(await characteristic.ReadAsync(ct));
    }

    /// <summary>Source (1 = Bluetooth SIG, 2 = USB), then vendor, product and version, little-endian.</summary>
    internal static PnpId? Parse(byte[]? value) =>
        value is { Length: >= 5 } && value[0] is 1 or 2
            ? new PnpId(BinaryPrimitives.ReadUInt16LittleEndian(value.AsSpan(1)), BinaryPrimitives.ReadUInt16LittleEndian(value.AsSpan(3)))
            : null;
}

internal sealed class AppleEarbudDevice : IEarbudDevice, IAsyncDisposable
{
    private readonly AppleAudioLink _audio;
    private readonly IBleLink? _link;
    private ConnectionState _last;
    private bool _disposed;

    public AppleEarbudDevice(DeviceIdentity identity, AppleAudioLink audio, IReadOnlyList<IFeature> features, IBleLink? link)
    {
        Identity = identity;
        _audio = audio;
        _link = link;
        Features = features;
        _last = Connection;
        _audio.Changed += OnAudioChanged;
        if (_link is not null)
        {
            _link.Closed += OnLinkClosed;
        }
    }

    public DeviceIdentity Identity { get; }

    public ConnectionState Connection => _audio.IsConnected(Identity.Id) ? ConnectionState.Connected : ConnectionState.Disconnected;

    public IReadOnlyCollection<IFeature> Features { get; }

    /// <summary>Samaat is looking for these earbuds' own side.</summary>
    public bool IsOpening { get; set; }

    /// <summary>When Samaat last searched for it (a <see cref="TimeProvider"/> timestamp); null once they left, so a return searches at once.</summary>
    public long? LookedAt { get; set; }

    /// <summary>Their own side is open.</summary>
    public bool IsOpen => _link is { IsOpen: true };

    public event EventHandler? ConnectionChanged;

    public event EventHandler? LinkLost;

    private void OnAudioChanged(object? sender, EventArgs e)
    {
        var now = Connection;
        if (now != _last)
        {
            _last = now;
            LookedAt = now == ConnectionState.Connected ? LookedAt : null;
            ConnectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnLinkClosed(object? sender, EventArgs e)
    {
        LookedAt = null;
        LinkLost?.Invoke(this, EventArgs.Empty);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _audio.Changed -= OnAudioChanged;
        if (_link is not null)
        {
            _link.Closed -= OnLinkClosed;
        }

        foreach (var feature in Features)
        {
            switch (feature)
            {
                case IAsyncDisposable asyncDisposable:
                    await asyncDisposable.DisposeAsync();
                    break;
                case IDisposable disposable:
                    disposable.Dispose();
                    break;
            }
        }

        _link?.Dispose();
    }
}
