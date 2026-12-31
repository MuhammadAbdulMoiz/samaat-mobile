using Android.Bluetooth;
using Android.Content;
using Samaat.Core.Battery;
using Samaat.Core.Bluetooth;
using Samaat.Core.Capabilities;
using Samaat.Core.Devices;
using Samaat.Core.Drivers;
using Samaat.Protocols.Standard;
using Samaat.Transport;

namespace Samaat.Platform.Android;

/// <summary>
/// The phone's paired Bluetooth audio devices as Samaat devices. Like the Windows source it resolves a driver from the
/// catalog and opens it over Android's RFCOMM and GATT, so the Jieli and Fast Pair drivers work on the phone too.
/// Android hides vendor and product IDs from apps, so models are matched by name and services. Unverified on hardware.
/// </summary>
public sealed class AndroidDeviceSource : IDeviceSource
{
    private static readonly TimeSpan DriverBudget = TimeSpan.FromSeconds(8);

    private readonly Context _context;
    private readonly AndroidPhoneAudio _audio;
    private readonly DriverRegistry _registry;
    private readonly TimeProvider _time;
    private readonly Dictionary<string, AndroidEarbudDevice> _devices = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, IDisposable> _reconnectWatches = new(StringComparer.OrdinalIgnoreCase);
    private readonly DriverRetrySchedule _retries;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private HashSet<string> _known = new(StringComparer.OrdinalIgnoreCase);

    public AndroidDeviceSource(Context context, AndroidPhoneAudio audio, DriverRegistry registry, TimeProvider? time = null)
    {
        _context = context.ApplicationContext ?? context;
        _audio = audio;
        _registry = registry;
        _time = time ?? TimeProvider.System;
        _retries = new DriverRetrySchedule(_time, () => DevicesChanged?.Invoke(this, EventArgs.Empty));
        _audio.Changed += OnAudioChanged;
    }

    public string Name => "Android Bluetooth";

    public event EventHandler? DevicesChanged;

    public async Task<IReadOnlyList<IEarbudDevice>> DiscoverAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken);
        try
        {
            var adapter = (_context.GetSystemService(Context.BluetoothService) as BluetoothManager)?.Adapter;
            if (adapter is null || _audio.Blocker is not null || adapter.BondedDevices is not { } bonded)
            {
                return [];
            }

            var round = _retries.TakeRound();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var bluetooth in bonded.Where(AndroidPhoneAudio.IsAudio))
            {
                if (bluetooth.Address is not { } address)
                {
                    continue;
                }

                seen.Add(address);
                if (_devices.TryGetValue(address, out var existing))
                {
                    if ((DriverRetry.CanReuse(existing, round) && !existing.SessionStale) || existing.Connection != ConnectionState.Connected)
                    {
                        continue;
                    }

                    // Connected now, and its driver never got a chance or lost its session: build it again.
                    await RemoveAsync(address);
                }

                var device = _devices[address] = await CreateAsync(bluetooth, address, cancellationToken);
                _retries.Track(address, device);
                Watch(address, device);
            }

            foreach (var gone in _devices.Keys.Except(seen).ToList())
            {
                await RemoveAsync(gone);
                _retries.Forget(gone);
            }

            _known = seen;
            return [.. _devices.Values];
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>As on Windows: a driver that hasn't opened gets its next chance when the earbuds connect, and so does one whose session can't outlive a disconnect.</summary>
    private void Watch(string address, AndroidEarbudDevice device)
    {
        if (DriverRetry.NeedsDriverRetry(device))
        {
            _reconnectWatches[address] = DriverRetry.WatchForReconnect(device, () => DevicesChanged?.Invoke(this, EventArgs.Empty));
        }
        else if (DriverRetry.NeedsRebuildOnReconnect(device))
        {
            _reconnectWatches[address] = DriverRetry.WatchForReconnect(device, () =>
            {
                device.SessionStale = true;
                DevicesChanged?.Invoke(this, EventArgs.Empty);
            });
        }
    }

    private async Task RemoveAsync(string address)
    {
        if (_reconnectWatches.Remove(address, out var watch))
        {
            watch.Dispose();
        }

        if (_devices.Remove(address, out var device))
        {
            await device.DisposeAsync();
        }
    }

    private async Task<AndroidEarbudDevice> CreateAsync(BluetoothDevice bluetooth, string address, CancellationToken cancellationToken)
    {
        var uuids = (bluetooth.GetUuids() ?? [])
            .Select(p => p.Uuid?.ToString())
            .Where(s => s is not null && Guid.TryParse(s, out _))
            .Select(s => Guid.Parse(s!))
            .ToHashSet();
        var name = AndroidPhoneAudio.DisplayName(bluetooth);
        var signals = new DeviceSignals(name, ClassOfDevice: bluetooth.BluetoothClass is { } c ? (uint)c.DeviceClass : null, ServiceUuids: uuids);
        var resolution = _registry.Resolve(signals);
        var features = new List<IFeature> { new DeviceDiagnostics(signals, resolution) };
        var tier = SupportTier.Basic;
        AndroidGattClient? gatt = null;

        if (resolution is { Kind: DriverResolutionKind.Driver, Driver: { } driver, Entry: { } entry } && _audio.IsConnected(address))
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            budget.CancelAfter(driver.OpenBudget ?? DriverBudget);
            gatt = new AndroidGattClient(_context, bluetooth);
            // One that gives nothing leaves the device basic; it's tried again a few times (DriverRetrySchedule), and when the earbuds reconnect.
            var opened = await DriverOpening.OpenAsync(driver, new DriverContext(signals, entry, new AndroidDeviceTransports(bluetooth, gatt, new AndroidLowEnergySearch(_context)), _time),
                address, budget.Token, cancellationToken);
            features.AddRange(opened);
            if (opened.Count > 0)
            {
                tier = SupportTier.Full;
            }

            if (tier != SupportTier.Full)
            {
                gatt.Dispose();
                gatt = null;
            }
        }

        // The desktop's fallbacks, in its order: a driver's battery, then the standard BLE Battery Service, then the OS level.
        if (!features.Any(f => f is IBatteryFeature) && _audio.IsConnected(address))
        {
            var bleGatt = gatt ?? new AndroidGattClient(_context, bluetooth);
            IBatteryFeature? standard = null;
            try
            {
                using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                budget.CancelAfter(TimeSpan.FromSeconds(3));
                standard = await GattBatteryFeature.CreateAsync(bleGatt, _time, budget.Token);
            }
            catch (Exception ex) when (ex is OperationCanceledException or Java.Lang.Exception or IOException)
            {
                // No BLE side, or it didn't answer in time.
            }

            if (standard is not null)
            {
                features.Add(standard);
                tier = tier == SupportTier.Basic ? SupportTier.Standard : tier;
                gatt ??= bleGatt;
            }
            else if (!ReferenceEquals(bleGatt, gatt))
            {
                bleGatt.Dispose();
            }
        }

        // The OS level always rides along: it fills in while a driver or GATT battery has nothing to show (Quantum read "–").
        var os = new AndroidBatteryFeature(_context, bluetooth, address, _audio.IsConnected(address), _time);
        if (features.OfType<IBatteryFeature>().FirstOrDefault() is { } primary)
        {
            features[features.IndexOf(primary)] = new FallbackBatteryFeature(primary, os);
        }
        else
        {
            features.Add(os);
        }

        var identity = new DeviceIdentity(address, name, Tier: tier, Details: new DeviceDetails
        {
            Address = address.ToUpperInvariant(),
            ServiceUuids = [.. uuids],
            Services = BluetoothServices.Labels(uuids),
        });
        return new AndroidEarbudDevice(identity, address, _audio, features, gatt);
    }

    private void OnAudioChanged(object? sender, EventArgs e)
    {
        // Pairing changes and permission grants change the list; connection changes are per device.
        var adapter = (_context.GetSystemService(Context.BluetoothService) as BluetoothManager)?.Adapter;
        var now = adapter?.BondedDevices?.Where(AndroidPhoneAudio.IsAudio).Select(d => d.Address ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        if (!now.SetEquals(_known))
        {
            DevicesChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public async ValueTask DisposeAsync()
    {
        _audio.Changed -= OnAudioChanged;
        _retries.Dispose();
        foreach (var address in _devices.Keys.ToList())
        {
            await RemoveAsync(address);
        }
    }
}

internal sealed class AndroidEarbudDevice : IEarbudDevice, IAsyncDisposable
{
    private readonly string _address;
    private readonly AndroidPhoneAudio _audio;
    private readonly AndroidGattClient? _gatt;
    private ConnectionState _last;

    /// <summary>Its driver's session ended with the connection and can't revive itself: the next round builds it again.</summary>
    internal volatile bool SessionStale;

    public AndroidEarbudDevice(DeviceIdentity identity, string address, AndroidPhoneAudio audio, IReadOnlyList<IFeature> features, AndroidGattClient? gatt)
    {
        Identity = identity;
        _address = address;
        _audio = audio;
        _gatt = gatt;
        Features = features;
        _last = Connection;
        _audio.Changed += OnAudioChanged;
    }

    public DeviceIdentity Identity { get; }

    public ConnectionState Connection => _audio.IsConnected(_address) ? ConnectionState.Connected : ConnectionState.Disconnected;

    public IReadOnlyCollection<IFeature> Features { get; }

    public event EventHandler? ConnectionChanged;

    private void OnAudioChanged(object? sender, EventArgs e)
    {
        var now = Connection;
        if (now == _last)
        {
            return;
        }

        _last = now;
        ConnectionChanged?.Invoke(this, EventArgs.Empty);
        if (now == ConnectionState.Connected && Features.OfType<IBatteryFeature>().FirstOrDefault() is { } battery)
        {
            _ = battery.RefreshAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _audio.Changed -= OnAudioChanged;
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

        _gatt?.Dispose();
    }
}


/// <summary>RFCOMM and GATT to one device, and the search for its LE side, for drivers.</summary>
internal sealed class AndroidDeviceTransports(BluetoothDevice device, AndroidGattClient gatt, AndroidLowEnergySearch search) : IDeviceTransports
{
    public IGattClient? Gatt => gatt;

    public ulong? Address => AndroidLowEnergySearch.AddressOf(device.Address);

    public Task<IReadOnlyList<LowEnergyAdvert>> ListenAsync(TimeSpan duration, Func<LowEnergyAdvert, bool> enough, CancellationToken cancellationToken = default) =>
        search.ListenAsync(duration, enough, cancellationToken);

    public Task<ILowEnergyLink?> ConnectAsync(LowEnergyAdvert advert, CancellationToken cancellationToken = default) => search.ConnectAsync(advert);

    public Task<IRfcommChannel?> OpenRfcommAsync(Guid serviceUuid, CancellationToken cancellationToken = default) =>
        AndroidRfcommChannel.OpenAsync(device, serviceUuid, cancellationToken);
}
