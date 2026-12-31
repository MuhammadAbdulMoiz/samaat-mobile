using System.Collections.Concurrent;
using CoreBluetooth;
using CoreFoundation;
using Foundation;
using Samaat.Core.Diagnostics;
using Samaat.Platform.Apple;
using Samaat.Transport;

namespace Samaat.iOS;

/// <summary>
/// Bluetooth Low Energy through Core Bluetooth. Everything Core Bluetooth is told or says runs on one queue, as it wants.
/// Unverified on hardware.
/// </summary>
internal sealed class IosBleRadio : CBCentralManagerDelegate, IBleRadio
{
    private const string Log = "iPhone Bluetooth";
    private static readonly TimeSpan ConnectTime = TimeSpan.FromSeconds(8);

    // Services earbuds have open while connected to the iPhone. iOS lists connected devices only by service.
    private static readonly CBUUID[] EarbudServices =
        [.. new[] { "1800", "180A", "180F", "AE00", "FE2C", "FEBE", "011CF5DA-0000-1000-8000-00805F9B34FB",
            "0000079A-D102-11E1-9B23-00025B00A5A5", "00001100-D102-11E1-9B23-00025B00A5A5",
            "65786365-6C70-6F69-6E74-2E636F6D0000", "A001" /* JBL, QCY */ }.Select(CBUUID.FromString)];

    private readonly DispatchQueue _queue = new("io.samaat.bluetooth");
    private readonly Lock _gate = new();
    private readonly Dictionary<string, (CBPeripheral Peripheral, BleSighting Sighting)> _heard = [];
    private readonly ConcurrentDictionary<string, IosBleLink> _links = new();
    private readonly SemaphoreSlim _looking = new(1, 1);
    private CBCentralManager? _central;
    private TaskCompletionSource? _heardMore;

    public IosBleRadio()
    {
        // Making the manager is what brings up iOS's question, so before the answer it waits for AskAsync.
        if (CBManager.Authorization == CBManagerAuthorization.AllowedAlways)
        {
            Open();
        }
    }

    public string? Blocker => CBManager.Authorization switch
    {
        CBManagerAuthorization.AllowedAlways => null,
        CBManagerAuthorization.NotDetermined => "Allow Samaat to use Bluetooth.",
        CBManagerAuthorization.Restricted => "This iPhone's restrictions keep Samaat from using Bluetooth.",
        _ => "Bluetooth is off for Samaat. Turn it on in Settings, Samaat.",
    };

    /// <summary>Until iOS has said, it counts as on: "off" would show a warning for the first moment of every start.</summary>
    public bool IsOn => _central is null || _central.State is CBManagerState.PoweredOn or CBManagerState.Unknown or CBManagerState.Resetting;

    public event EventHandler? Changed;

    private CBCentralManager Open() => _central ??= new CBCentralManager(this, _queue, new CBCentralInitOptions { ShowPowerAlert = false });

    /// <summary>Brings up iOS's question and returns once it is answered (or after a minute without one).</summary>
    public async Task AskAsync()
    {
        var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, EventArgs e)
        {
            if (CBManager.Authorization != CBManagerAuthorization.NotDetermined)
            {
                answered.TrySetResult();
            }
        }

        Changed += OnChanged;
        try
        {
            Open();
            await Task.WhenAny(answered.Task, Task.Delay(TimeSpan.FromMinutes(1)));
        }
        finally
        {
            Changed -= OnChanged;
        }
    }

    public async Task<IReadOnlyList<BleSighting>> LookAsync(TimeSpan time, Func<IReadOnlyList<BleSighting>, bool> enough, CancellationToken ct)
    {
        await _looking.WaitAsync(ct); // one scan at a time: stopping one would stop the other
        var central = Open();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(time);
            lock (_gate)
            {
                _heard.Clear();
            }

            while (central.State is CBManagerState.Unknown or CBManagerState.Resetting && !timeout.IsCancellationRequested)
            {
                await Task.Delay(100, ct);
            }

            if (central.State != CBManagerState.PoweredOn)
            {
                return [];
            }

            _queue.DispatchAsync(() =>
            {
                foreach (var peripheral in central.RetrieveConnectedPeripherals(EarbudServices))
                {
                    Hear(peripheral, peripheral.Name, null, 0, true);
                }

                central.ScanForPeripherals((CBUUID[]?)null!);
            });

            while (true)
            {
                Task more;
                IReadOnlyList<BleSighting> heard;
                lock (_gate)
                {
                    heard = Sightings();
                    _heardMore = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    more = _heardMore.Task;
                }

                if (enough(heard))
                {
                    // Earbuds can show two devices at once: let the second one of the same moment in too.
                    await Task.Delay(300, ct);
                    lock (_gate)
                    {
                        return Sightings();
                    }
                }

                try
                {
                    await more.WaitAsync(timeout.Token);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    lock (_gate)
                    {
                        return Sightings();
                    }
                }
            }
        }
        finally
        {
            _queue.DispatchAsync(() =>
            {
                if (central.State == CBManagerState.PoweredOn)
                {
                    central.StopScan();
                }
            });
            _looking.Release();
        }
    }

    private IReadOnlyList<BleSighting> Sightings() => [.. _heard.Values.Select(h => h.Sighting)];

    private void Hear(CBPeripheral peripheral, string? name, byte[]? data, int rssi, bool connected)
    {
        var id = peripheral.Identifier.AsString();
        TaskCompletionSource? more;
        lock (_gate)
        {
            // A device says its name and its data in separate announcements: keep what an earlier one gave.
            var before = _heard.TryGetValue(id, out var known) ? known.Sighting : null;
            _heard[id] = (peripheral, new BleSighting(id, name ?? before?.Name, data ?? before?.ManufacturerData,
                before is null ? rssi : Math.Max(rssi, before.Rssi), connected || before?.IsConnected == true));
            more = _heardMore;
        }

        more?.TrySetResult();
    }

    public async Task<IBleLink?> ConnectAsync(string id, CancellationToken ct)
    {
        CBPeripheral peripheral;
        lock (_gate)
        {
            if (!_heard.TryGetValue(id, out var known))
            {
                return null;
            }

            peripheral = known.Peripheral;
        }

        var central = Open();
        var link = new IosBleLink(peripheral, _queue, () => central.CancelPeripheralConnection(peripheral));
        if (_links.TryGetValue(id, out var old))
        {
            old.Dispose();
        }

        _links[id] = link;
        _queue.DispatchAsync(() => central.ConnectPeripheral(peripheral, (NSDictionary?)null));
        try
        {
            await link.Ready.WaitAsync(ConnectTime, ct);
            return link;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException)
        {
            SamaatLog.Info(Log, "A device didn't open", ex);
            link.Dispose();
            return null;
        }
        catch
        {
            link.Dispose();
            throw;
        }
    }

    private IosBleLink? LinkOf(CBPeripheral peripheral) => _links.GetValueOrDefault(peripheral.Identifier.AsString());

    public override void UpdatedState(CBCentralManager central)
    {
        if (central.State != CBManagerState.PoweredOn)
        {
            // Turning Bluetooth off ends every connection without another word from iOS.
            foreach (var link in _links.Values)
            {
                link.End("Bluetooth turned off");
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public override void DiscoveredPeripheral(CBCentralManager central, CBPeripheral peripheral, NSDictionary advertisementData, NSNumber RSSI)
    {
        var name = (advertisementData[CBAdvertisement.DataLocalNameKey] as NSString)?.ToString() ?? peripheral.Name;
        var data = (advertisementData[CBAdvertisement.DataManufacturerDataKey] as NSData)?.ToArray();
        // 127 is Core Bluetooth's "unknown", not the strongest signal there is.
        Hear(peripheral, name, data, RSSI.Int32Value == 127 ? -127 : RSSI.Int32Value, false);
    }

    public override void ConnectedPeripheral(CBCentralManager central, CBPeripheral peripheral) => LinkOf(peripheral)?.Connected();

    public override void FailedToConnectPeripheral(CBCentralManager central, CBPeripheral peripheral, NSError? error) =>
        LinkOf(peripheral)?.End(error?.LocalizedDescription ?? "The connection failed");

    public override void DisconnectedPeripheral(CBCentralManager central, CBPeripheral peripheral, NSError? error) =>
        LinkOf(peripheral)?.End(error?.LocalizedDescription ?? "The connection ended");
}

/// <summary>One connection. Core Bluetooth answers a request by calling back, so requests go one at a time.</summary>
internal sealed class IosBleLink(CBPeripheral peripheral, DispatchQueue queue, Action disconnect) : CBPeripheralDelegate, IBleLink
{
    private static readonly TimeSpan AnswerTime = TimeSpan.FromSeconds(5);

    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly ConcurrentDictionary<string, Action<byte[]>> _subscribers = new();
    private readonly Lock _gate = new();
    private Request? _request;
    private TaskCompletionSource? _roomToWrite;
    private int _ended;
    private int _disposed;

    private sealed record Request(string What, TaskCompletionSource<byte[]?> Answer);

    /// <summary>Completes once the services are known; fails with <see cref="IOException"/> when the connection ends first.</summary>
    public Task Ready => _ready.Task;

    public IReadOnlySet<Guid> ServiceUuids { get; private set; } = new HashSet<Guid>();

    public bool IsOpen => _ready.Task.IsCompletedSuccessfully && Volatile.Read(ref _ended) == 0 && Volatile.Read(ref _disposed) == 0;

    public event EventHandler? Closed;

    // From the radio

    public void Connected()
    {
        peripheral.Delegate = this;
        peripheral.DiscoverServices();
    }

    public void End(string why)
    {
        if (Interlocked.Exchange(ref _ended, 1) != 0)
        {
            return;
        }

        var opened = _ready.Task.IsCompletedSuccessfully;
        _ready.TrySetException(new IOException(why));
        Request? request;
        TaskCompletionSource? room;
        lock (_gate)
        {
            (request, room) = (_request, _roomToWrite);
        }

        request?.Answer.TrySetException(new IOException(why));
        room?.TrySetException(new IOException(why));
        if (opened && Volatile.Read(ref _disposed) == 0)
        {
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }

    // For drivers

    public async Task<IReadOnlyList<IGattService>> GetServicesAsync(Guid serviceUuid, CancellationToken cancellationToken = default)
    {
        var services = (peripheral.Services ?? []).Where(s => ToGuid(s.UUID) == serviceUuid).ToList();
        foreach (var service in services.Where(s => s.Characteristics is null))
        {
            await AskAsync($"characteristics {service.UUID}", () => peripheral.DiscoverCharacteristics(service), cancellationToken);
        }

        return [.. services.Select(s => (IGattService)new Service(this, s))];
    }

    /// <summary>Sends one request and waits for its answer. Null when iOS reported an error or nothing came in time.</summary>
    private async Task<byte[]?> AskAsync(string what, Action send, CancellationToken ct)
    {
        await _turn.WaitAsync(ct);
        var request = new Request(what, new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously));
        try
        {
            lock (_gate)
            {
                _request = request;
            }

            if (!IsOpen)
            {
                return null;
            }

            queue.DispatchAsync(() => send());
            return await request.Answer.Task.WaitAsync(AnswerTime, ct);
        }
        catch (Exception ex) when (ex is TimeoutException or IOException)
        {
            return null;
        }
        finally
        {
            lock (_gate)
            {
                _request = null;
            }

            _turn.Release();
        }
    }

    private bool Answer(string what, NSError? error, byte[]? value)
    {
        Request? request;
        lock (_gate)
        {
            request = _request?.What == what ? _request : null;
        }

        return request?.Answer.TrySetResult(error is null ? value ?? [] : null) == true;
    }

    private async Task<bool> WriteAsync(CBCharacteristic characteristic, byte[] data, bool withoutResponse, CancellationToken ct)
    {
        // The kind asked for, when the characteristic takes it; otherwise the kind it does take.
        var takesResponse = characteristic.Properties.HasFlag(CBCharacteristicProperties.Write);
        var takesNone = characteristic.Properties.HasFlag(CBCharacteristicProperties.WriteWithoutResponse);
        if (takesResponse && !(withoutResponse && takesNone))
        {
            return await AskAsync($"write {Key(characteristic)}",
                () => peripheral.WriteValue(NSData.FromArray(data), characteristic, CBCharacteristicWriteType.WithResponse), ct) is not null;
        }

        await _turn.WaitAsync(ct);
        try
        {
            var limit = Math.Max(20, (int)peripheral.GetMaximumWriteValueLength(CBCharacteristicWriteType.WithoutResponse));
            foreach (var part in data.Chunk(limit))
            {
                await RoomToWriteAsync(ct);
                if (!IsOpen)
                {
                    return false;
                }

                queue.DispatchAsync(() => peripheral.WriteValue(NSData.FromArray(part), characteristic, CBCharacteristicWriteType.WithoutResponse));
            }

            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException)
        {
            return false;
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>iOS silently drops writes without a response while its buffer is full, so wait until it says there is room.</summary>
    private async Task RoomToWriteAsync(CancellationToken ct)
    {
        var room = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _roomToWrite = room;
        }

        queue.DispatchAsync(() =>
        {
            if (peripheral.CanSendWriteWithoutResponse)
            {
                room.TrySetResult();
            }
        });
        await room.Task.WaitAsync(AnswerTime, ct);
    }

    // From Core Bluetooth

    public override void DiscoveredService(CBPeripheral peripheral, NSError? error)
    {
        if (error is not null)
        {
            _ready.TrySetException(new IOException(error.LocalizedDescription));
            return;
        }

        ServiceUuids = (peripheral.Services ?? []).Select(s => ToGuid(s.UUID)).OfType<Guid>().ToHashSet();
        _ready.TrySetResult();
    }

    public override void DiscoveredCharacteristics(CBPeripheral peripheral, CBService service, NSError? error) =>
        Answer($"characteristics {service.UUID}", error, null);

    public override void DiscoveredDescriptor(CBPeripheral peripheral, CBCharacteristic characteristic, NSError? error) =>
        Answer($"descriptors {Key(characteristic)}", error, null);

    public override void UpdatedCharacterteristicValue(CBPeripheral peripheral, CBCharacteristic characteristic, NSError? error)
    {
        var value = characteristic.Value?.ToArray();
        // The same callback brings the answer to a read and an unasked notification.
        if (!Answer($"read {Key(characteristic)}", error, value) && error is null && value is not null
            && _subscribers.TryGetValue(Key(characteristic), out var subscriber))
        {
            subscriber(value);
        }
    }

    public override void UpdatedValue(CBPeripheral peripheral, CBDescriptor descriptor, NSError? error) =>
        Answer($"descriptor {descriptor.UUID}", error, (descriptor.Value as NSData)?.ToArray());

    public override void WroteCharacteristicValue(CBPeripheral peripheral, CBCharacteristic characteristic, NSError? error) =>
        Answer($"write {Key(characteristic)}", error, null);

    public override void UpdatedNotificationState(CBPeripheral peripheral, CBCharacteristic characteristic, NSError? error) =>
        Answer($"notify {Key(characteristic)}", error, null);

    public override void IsReadyToSendWriteWithoutResponse(CBPeripheral peripheral)
    {
        lock (_gate)
        {
            _roomToWrite?.TrySetResult();
        }
    }

    /// <summary>Some earbuds change their services when they switch mode; the characteristics in hand are dead then.</summary>
    public override void ModifiedServices(CBPeripheral peripheral, CBService[] services) => End("The device changed its services");

    private static string Key(CBCharacteristic characteristic) => $"{characteristic.Service?.UUID}/{characteristic.UUID}/{characteristic.Handle}";

    /// <summary>Core Bluetooth writes assigned numbers short: "AE00" is 0000AE00-0000-1000-8000-00805F9B34FB.</summary>
    private static Guid? ToGuid(CBUUID uuid) => uuid.Uuid switch
    {
        { Length: 4 } s when ushort.TryParse(s, System.Globalization.NumberStyles.AllowHexSpecifier, null, out var number) => BluetoothUuid.FromShort(number),
        { Length: 8 } s => Guid.TryParse($"{s}-0000-1000-8000-00805f9b34fb", out var g) ? g : null,
        { } s => Guid.TryParse(s, out var g) ? g : null,
        null => null,
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _subscribers.Clear();
            queue.DispatchAsync(() =>
            {
                peripheral.Delegate = null!;
                disconnect();
                base.Dispose(disposing);
            });
            End("Closed");
            return;
        }

        if (!disposing)
        {
            base.Dispose(disposing);
        }
    }

    private sealed class Service(IosBleLink link, CBService service) : IGattService
    {
        public Guid Uuid { get; } = ToGuid(service.UUID) ?? Guid.Empty;

        public Task<IReadOnlyList<IGattCharacteristic>> GetCharacteristicsAsync(Guid characteristicUuid, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<IGattCharacteristic>>([.. (service.Characteristics ?? [])
                .Where(c => ToGuid(c.UUID) == characteristicUuid).Select(c => (IGattCharacteristic)new Characteristic(link, c))]);
    }

    private sealed class Characteristic(IosBleLink link, CBCharacteristic characteristic) : IGattCharacteristic
    {
        private readonly CBPeripheral _peripheral = link.Peripheral;

        public Guid Uuid { get; } = ToGuid(characteristic.UUID) ?? Guid.Empty;

        public bool CanRead => characteristic.Properties.HasFlag(CBCharacteristicProperties.Read);

        public bool CanNotify => characteristic.Properties.HasFlag(CBCharacteristicProperties.Notify)
            || characteristic.Properties.HasFlag(CBCharacteristicProperties.Indicate);

        public bool CanWrite => characteristic.Properties.HasFlag(CBCharacteristicProperties.Write)
            || characteristic.Properties.HasFlag(CBCharacteristicProperties.WriteWithoutResponse);

        public Task<bool> WriteAsync(ReadOnlyMemory<byte> data, bool withoutResponse, CancellationToken cancellationToken = default) =>
            CanWrite ? link.WriteAsync(characteristic, data.ToArray(), withoutResponse, cancellationToken) : Task.FromResult(false);

        public Task<byte[]?> ReadAsync(CancellationToken cancellationToken = default) =>
            link.AskAsync($"read {Key(characteristic)}", () => _peripheral.ReadValue(characteristic), cancellationToken);

        public async Task<byte[]?> ReadDescriptorAsync(Guid descriptorUuid, CancellationToken cancellationToken = default)
        {
            if (characteristic.Descriptors is null)
            {
                await link.AskAsync($"descriptors {Key(characteristic)}", () => _peripheral.DiscoverDescriptors(characteristic), cancellationToken);
            }

            return (characteristic.Descriptors ?? []).FirstOrDefault(d => ToGuid(d.UUID) == descriptorUuid) is { } descriptor
                ? await link.AskAsync($"descriptor {descriptor.UUID}", () => _peripheral.ReadValue(descriptor), cancellationToken)
                : null;
        }

        public async Task<IAsyncDisposable> SubscribeAsync(Action<byte[]> onValue, CancellationToken cancellationToken = default)
        {
            var key = Key(characteristic);
            link._subscribers[key] = onValue;
            await link.AskAsync($"notify {key}", () => _peripheral.SetNotifyValue(true, characteristic), cancellationToken);
            return new Subscription(async () =>
            {
                link._subscribers.TryRemove(key, out _);
                if (link.IsOpen)
                {
                    await link.AskAsync($"notify {key}", () => _peripheral.SetNotifyValue(false, characteristic), CancellationToken.None);
                }
            });
        }
    }

    private CBPeripheral Peripheral => peripheral;

    private sealed class Subscription(Func<Task> end) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await end();
    }
}
