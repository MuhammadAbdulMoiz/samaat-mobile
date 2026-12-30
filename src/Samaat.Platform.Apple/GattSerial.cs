// SPDX-License-Identifier: GPL-3.0-or-later
// The Soundcore service and characteristic IDs are from https://github.com/Oppzippy/OpenSCQ30 v1.19.3 @ cea547dcac5d4dba62070da0a8b3bc2a981aa43e,
// lib/src/device_utils.rs, Copyright (c) 2023 Kyle Scheuing and contributors, GPL-3.0. Changes: only the IDs are used, in C#.

using Samaat.Transport;

namespace Samaat.Platform.Apple;

/// <summary>
/// Vendors whose serial protocol also runs over Bluetooth Low Energy, byte for byte: one characteristic to write, one that
/// notifies. iOS gives apps no RFCOMM (that needs Apple's MFi programme), so this is the only way in for those drivers.
/// </summary>
internal sealed record GattSerialPort(Func<Guid, bool> IsService, Guid Write, Guid Notify)
{
    // Soundcore devices share this ID except for its first two bytes, which differ per model.
    private static readonly Guid Soundcore = Guid.Parse("011cf5da-0000-1000-8000-00805f9b34fb");

    public static IReadOnlyList<GattSerialPort> Known { get; } =
    [
        new(IsSoundcore, BluetoothUuid.FromShort(0x7777), BluetoothUuid.FromShort(0x8888)),
    ];

    private static bool IsSoundcore(Guid uuid) =>
        uuid.ToByteArray(bigEndian: true).AsSpan(2).SequenceEqual(Soundcore.ToByteArray(bigEndian: true).AsSpan(2));

    /// <summary>Opens the first known port the device has; null when it has none or refuses it.</summary>
    public static async Task<IRfcommChannel?> OpenAsync(IBleLink link, Guid serviceUuid, CancellationToken ct)
    {
        foreach (var port in Known)
        {
            if (link.ServiceUuids.Where(port.IsService).Cast<Guid?>().FirstOrDefault() is not { } uuid
                || (await link.GetServicesAsync(uuid, ct)).FirstOrDefault() is not { } service)
            {
                continue;
            }

            var write = (await service.GetCharacteristicsAsync(port.Write, ct)).FirstOrDefault(c => c.CanWrite);
            var notify = (await service.GetCharacteristicsAsync(port.Notify, ct)).FirstOrDefault(c => c.CanNotify);
            if (write is not null && notify is not null)
            {
                return await GattSerialChannel.OpenAsync(link, serviceUuid, write, notify, ct);
            }
        }

        return null;
    }
}

/// <summary>A serial channel carried by two Bluetooth Low Energy characteristics.</summary>
internal sealed class GattSerialChannel : IRfcommChannel
{
    private readonly IBleLink _link;
    private readonly IGattCharacteristic _write;
    private readonly RfcommReceiveBuffer _received;
    private IAsyncDisposable? _subscription;
    private int _closed;

    private GattSerialChannel(IBleLink link, Guid serviceUuid, IGattCharacteristic write)
    {
        _link = link;
        _write = write;
        _received = new RfcommReceiveBuffer(this);
        ServiceUuid = serviceUuid;
        _link.Closed += OnLinkClosed;
    }

    public static async Task<GattSerialChannel> OpenAsync(
        IBleLink link, Guid serviceUuid, IGattCharacteristic write, IGattCharacteristic notify, CancellationToken ct)
    {
        var channel = new GattSerialChannel(link, serviceUuid, write);
        try
        {
            channel._subscription = await notify.SubscribeAsync(chunk => channel._received.Publish(chunk), ct);
            return channel;
        }
        catch
        {
            await channel.DisposeAsync();
            throw;
        }
    }

    public Guid ServiceUuid { get; }

    public bool IsClosed => Volatile.Read(ref _closed) != 0;

    public event EventHandler<ReadOnlyMemory<byte>>? Received
    {
        add => _received.Add(value!);
        remove => _received.Remove(value!);
    }

    public event EventHandler? Closed;

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        if (IsClosed || !await _write.WriteAsync(data, withoutResponse: false, cancellationToken))
        {
            throw new IOException("The earbuds didn't take the command.");
        }
    }

    private void OnLinkClosed(object? sender, EventArgs e) => Close();

    private void Close()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 0)
        {
            _link.Closed -= OnLinkClosed;
            Closed?.Invoke(this, EventArgs.Empty);
        }
    }

    public async ValueTask DisposeAsync()
    {
        Close();
        if (Interlocked.Exchange(ref _subscription, null) is { } subscription)
        {
            await subscription.DisposeAsync();
        }
    }
}

/// <summary>What a driver can use on an iPhone: Bluetooth Low Energy, and a serial port only where one runs over it.</summary>
internal sealed class AppleTransports(IBleLink link) : IDeviceTransports
{
    public IGattClient Gatt => link;

    public Task<IRfcommChannel?> OpenRfcommAsync(Guid serviceUuid, CancellationToken cancellationToken = default) =>
        GattSerialPort.OpenAsync(link, serviceUuid, cancellationToken);
}
