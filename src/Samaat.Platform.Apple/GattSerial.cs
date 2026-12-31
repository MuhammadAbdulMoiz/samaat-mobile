// SPDX-License-Identifier: GPL-3.0-or-later
// Service and characteristic IDs, and what differs from the serial port, are from these projects. Changes: only the facts are used, in C#.
// Soundcore: https://github.com/Oppzippy/OpenSCQ30 v1.19.3 @ cea547dcac5d4dba62070da0a8b3bc2a981aa43e, lib/src/device_utils.rs, Copyright (c) 2023 Kyle Scheuing and contributors, GPL-3.0.
// OnePlus, OPPO, realme: https://github.com/himanshudev28/OneBuds @ dd8167e884ee40aeffd7a88d21e89de9ee6f3988, Sources/OneBudsBluetooth/BLETransport.swift, Copyright (c) 2026 Himanshu Singh, MIT.
// Bose: https://github.com/depau/bosectl-android @ 1ece0cd68e9b35496361ef3b186aa4af0783e7b7, bmap/src/main/java/eu/depau/bosectl/bmap/GattTransport.kt and BleFraming.kt, GPL-3.0.
// GAIA: https://github.com/Omega-Destroyer/PairFree @ 67877f47ebce79ce2893799384f36ee48eb0e36e, docs/soundpeats/PROTOCOL.md section 6, GPL-3.0.

using Samaat.Transport;

namespace Samaat.Platform.Apple;

/// <summary>
/// Vendors whose serial protocol also runs over Bluetooth Low Energy: one characteristic to write, one that notifies. iOS
/// gives apps no RFCOMM (that needs Apple's MFi programme), so this is the only way in for those drivers.
/// </summary>
/// <param name="IsService">Whether a service is this vendor's.</param>
/// <param name="Characteristics">Where to write and where to listen, best first.</param>
/// <param name="Wire">How the serial bytes travel; a new one per channel, because it can hold half a message.</param>
internal sealed record GattSerialPort(Func<Guid, bool> IsService, IReadOnlyList<(Guid Write, Guid Notify)> Characteristics, Func<IGattWire> Wire)
{
    // Soundcore devices share this ID except for its first two bytes, which differ per model.
    private static readonly Guid Soundcore = Guid.Parse("011cf5da-0000-1000-8000-00805f9b34fb");

    internal static readonly Guid Oppo = Guid.Parse("0000079a-d102-11e1-9b23-00025b00a5a5");
    internal static readonly Guid Gaia = Guid.Parse("00001100-d102-11e1-9b23-00025b00a5a5");
    internal static readonly Guid Bose = BluetoothUuid.FromShort(0xFEBE);

    public static IReadOnlyList<GattSerialPort> Known { get; } =
    [
        new(IsSoundcore, [(BluetoothUuid.FromShort(0x7777), BluetoothUuid.FromShort(0x8888))], () => new PlainWire()),
        // Its author ran every feature of a OnePlus Buds 3 this way, through Apple's Core Bluetooth on a Mac.
        new(Oppo.Equals, [(Guid.Parse("0100079a-d102-11e1-9b23-00025b00a5a5"), Guid.Parse("0200079a-d102-11e1-9b23-00025b00a5a5"))], () => new PlainWire()),
        // The first characteristic wants an encrypted link; on the other one the earbuds answer almost nothing. Tried by its author on QC Ultra Earbuds (2nd gen).
        new(Bose.Equals, [Both("c65b8f2f-aee2-4c89-b758-bc4892d6f2d8"), Both("d417c028-9818-4354-99d1-2ac09d074591")], () => new BoseWire()),
        // Tried by its author on SoundPEATS H3.
        new(Gaia.Equals, [(Guid.Parse("00001101-d102-11e1-9b23-00025b00a5a5"), Guid.Parse("00001102-d102-11e1-9b23-00025b00a5a5"))], () => new GaiaWire()),
    ];

    /// <summary>Whether a service is one of these vendors'.</summary>
    public static bool IsKnown(Guid service) => Known.Any(p => p.IsService(service));

    private static (Guid Write, Guid Notify) Both(string uuid) => (Guid.Parse(uuid), Guid.Parse(uuid));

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

            foreach (var (writeId, notifyId) in port.Characteristics)
            {
                var write = (await service.GetCharacteristicsAsync(writeId, ct)).FirstOrDefault(c => c.CanWrite);
                var notify = (await service.GetCharacteristicsAsync(notifyId, ct)).FirstOrDefault(c => c.CanNotify);
                if (write is not null && notify is not null)
                {
                    return await GattSerialChannel.OpenAsync(link, serviceUuid, write, notify, port.Wire(), ct);
                }
            }
        }

        return null;
    }
}

/// <summary>Turns what a driver writes to a serial port into Bluetooth Low Energy writes, and notifications back into serial bytes.</summary>
internal interface IGattWire
{
    IEnumerable<ReadOnlyMemory<byte>> Split(ReadOnlyMemory<byte> message);

    /// <summary>The serial bytes a notification completes, or null when it completes none.</summary>
    byte[]? Join(byte[] notification);
}

/// <summary>The same bytes both ways.</summary>
internal sealed class PlainWire : IGattWire
{
    public IEnumerable<ReadOnlyMemory<byte>> Split(ReadOnlyMemory<byte> message) => [message];

    public byte[]? Join(byte[] notification) => notification;
}

/// <summary>Bose puts one byte before each part: the last part's number in its upper half, this part's in its lower half.</summary>
internal sealed class BoseWire : IGattWire
{
    /// <summary>What fits beside that byte in the smallest write every Bluetooth Low Energy link allows (20 bytes).</summary>
    internal const int PartLength = 19;
    private const int MostParts = 16;

    private readonly List<byte> _message = [];
    private int _expected;

    public IEnumerable<ReadOnlyMemory<byte>> Split(ReadOnlyMemory<byte> message)
    {
        var last = Math.Max(0, (message.Length - 1) / PartLength);
        if (last >= MostParts)
        {
            throw new IOException($"A message of {message.Length} bytes is too long for Bose's Bluetooth Low Energy side.");
        }

        return [.. Enumerable.Range(0, last + 1).Select(i => (ReadOnlyMemory<byte>)
            (byte[])[(byte)((last << 4) | i), .. message.Span[(i * PartLength)..Math.Min(message.Length, (i + 1) * PartLength)]])];
    }

    public byte[]? Join(byte[] notification)
    {
        if (notification.Length == 0)
        {
            return null;
        }

        var (last, index) = (notification[0] >> 4, notification[0] & 0x0F);
        if (index != _expected)
        {
            // A part went missing: drop the rest of that message rather than join two into one.
            _message.Clear();
            _expected = 0;
            if (index != 0)
            {
                return null;
            }
        }

        _message.AddRange(notification.AsSpan(1));
        if (index < last)
        {
            _expected = index + 1;
            return null;
        }

        byte[] whole = [.. _message];
        _message.Clear();
        _expected = 0;
        return whole;
    }
}

/// <summary>Qualcomm's GAIA leaves its frame header (FF, version, flags, length) off on Bluetooth Low Energy: one write or notification is one message.</summary>
internal sealed class GaiaWire : IGattWire
{
    private const int HeaderLength = 4;
    private const byte Start = 0xFF;
    private const byte Version = 3;
    private const byte LongLength = 0x02;

    public IEnumerable<ReadOnlyMemory<byte>> Split(ReadOnlyMemory<byte> message)
    {
        if (message.Length <= HeaderLength || message.Span[0] != Start)
        {
            return [message];
        }

        // This flag makes the length two bytes instead of one.
        return [message[(HeaderLength + ((message.Span[2] & LongLength) != 0 ? 1 : 0))..]];
    }

    public byte[]? Join(byte[] notification)
    {
        if (notification.Length < HeaderLength || notification[0] == Start)
        {
            return notification; // some models send the whole frame here too
        }

        var length = notification.Length - HeaderLength; // the vendor and the command don't count
        return [Start, Version, (byte)(length >> 8), (byte)length, .. notification];
    }
}

/// <summary>A serial channel carried by two Bluetooth Low Energy characteristics.</summary>
internal sealed class GattSerialChannel : IRfcommChannel
{
    private readonly IBleLink _link;
    private readonly IGattCharacteristic _write;
    private readonly IGattWire _wire;
    private readonly RfcommReceiveBuffer _received;
    private IAsyncDisposable? _subscription;
    private int _closed;

    private GattSerialChannel(IBleLink link, Guid serviceUuid, IGattCharacteristic write, IGattWire wire)
    {
        _link = link;
        _write = write;
        _wire = wire;
        _received = new RfcommReceiveBuffer(this);
        ServiceUuid = serviceUuid;
        _link.Closed += OnLinkClosed;
    }

    public static async Task<GattSerialChannel> OpenAsync(
        IBleLink link, Guid serviceUuid, IGattCharacteristic write, IGattCharacteristic notify, IGattWire wire, CancellationToken ct)
    {
        var channel = new GattSerialChannel(link, serviceUuid, write, wire);
        try
        {
            channel._subscription = await notify.SubscribeAsync(channel.OnNotification, ct);
            return channel;
        }
        catch
        {
            await channel.DisposeAsync();
            throw;
        }
    }

    private void OnNotification(byte[] value)
    {
        if (_wire.Join(value) is { Length: > 0 } bytes)
        {
            _received.Publish(bytes);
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
        foreach (var part in _wire.Split(data))
        {
            if (IsClosed || !await _write.WriteAsync(part, withoutResponse: false, cancellationToken))
            {
                throw new IOException("The earbuds didn't take the command.");
            }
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

    /// <summary>Bose's drivers ask for a channel number; over Bluetooth Low Energy there is one port, whatever the number.</summary>
    public Task<IRfcommChannel?> OpenRfcommChannelAsync(byte channel, CancellationToken cancellationToken = default) =>
        link.ServiceUuids.Contains(GattSerialPort.Bose)
            ? GattSerialPort.OpenAsync(link, GattSerialPort.Bose, cancellationToken)
            : Task.FromResult<IRfcommChannel?>(null);
}
