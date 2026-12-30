using System.Net;
using System.Net.Sockets;
using Samaat.Core.Diagnostics;
using Samaat.Handoff;
using Samaat.Handoff.Discovery;
using Samaat.Handoff.Protocol;

namespace Samaat.Platform.Apple;

/// <summary>
/// Finds computers running Samaat without hearing their announcements: iOS delivers a broadcast only to apps with a
/// permission Apple grants case by case, and never to one installed with a free account. So the iPhone knocks on Samaat's
/// port at each address of its own Wi-Fi (at most 254), only while the person is looking for a computer to pair with.
/// Nothing is sent; who answers is settled by the pairing code. Unverified on an iPhone.
/// </summary>
public sealed class NetworkSweep : IBeaconListener
{
    private const int AtOnce = 64;
    private static readonly TimeSpan Knock = TimeSpan.FromMilliseconds(700);
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Idle = TimeSpan.FromMilliseconds(500);

    private readonly Func<bool> _wanted;
    private readonly Func<IReadOnlyList<(IPAddress Address, IPAddress Mask)>> _interfaces;
    private readonly int _port;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _cts = new();
    private Task _loop = Task.CompletedTask;
    private bool _started;

    /// <param name="wanted">True while someone is looking at the list of computers.</param>
    public NetworkSweep(Func<bool> wanted, Func<IReadOnlyList<(IPAddress Address, IPAddress Mask)>>? interfaces = null,
        int port = PhoneLinkHostOptions.DefaultPort, TimeProvider? time = null)
    {
        _wanted = wanted;
        _interfaces = interfaces ?? LocalNetwork.Interfaces;
        _port = port;
        _time = time ?? TimeProvider.System;
    }

    public event EventHandler<HeardBeacon>? Heard;

    public void Start()
    {
        if (!_started)
        {
            _started = true;
            _loop = Task.Run(() => LoopAsync(_cts.Token));
        }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var wanted = _wanted();
                if (wanted)
                {
                    await SweepAsync(ct);
                }

                await Task.Delay(wanted ? Pause : Idle, _time, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                SamaatLog.Info("Computer search", "Looking for computers failed; trying again", ex);
                await Task.Delay(Pause, _time, CancellationToken.None);
            }
        }
    }

    internal async Task SweepAsync(CancellationToken ct)
    {
        await Parallel.ForEachAsync(Targets(_interfaces()), new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = ct }, async (address, token) =>
        {
            if (await AnswersAsync(address, token))
            {
                var beacon = new Beacon(MessageCodec.ProtocolVersion, $"lan-{address}", $"Computer at {address}", _port, Pairing: true);
                Heard?.Invoke(this, new HeardBeacon(beacon, new IPEndPoint(address, _port), _time.GetUtcNow()));
            }
        });
    }

    private async Task<bool> AnswersAsync(IPAddress address, CancellationToken ct)
    {
        using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Knock);
        try
        {
            await socket.ConnectAsync(new IPEndPoint(address, _port), timeout.Token);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>Every other address beside the iPhone's own on private networks: the subnet, or its nearest 254 when it's larger.</summary>
    public static IReadOnlyList<IPAddress> Targets(IReadOnlyList<(IPAddress Address, IPAddress Mask)> interfaces)
    {
        var targets = new HashSet<IPAddress>();
        foreach (var (address, mask) in interfaces)
        {
            if (address.AddressFamily != AddressFamily.InterNetwork || mask.AddressFamily != AddressFamily.InterNetwork || !IsPrivate(address))
            {
                continue;
            }

            var own = ToNumber(address);
            var hostBits = ~ToNumber(mask);
            if (hostBits == 0)
            {
                continue; // a point-to-point link (mobile data, a VPN) has no neighbours
            }

            hostBits = Math.Min(hostBits, 0xFF);
            var network = own & ~hostBits;
            for (var host = 1u; host < hostBits; host++)
            {
                if ((network | host) != own)
                {
                    targets.Add(FromNumber(network | host));
                }
            }
        }

        return [.. targets];
    }

    private static bool IsPrivate(IPAddress address) => address.GetAddressBytes() switch
    {
        [10, ..] => true,
        [172, >= 16 and < 32, ..] => true,
        [192, 168, ..] => true,
        _ => false,
    };

    private static uint ToNumber(IPAddress address) =>
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(address.GetAddressBytes());

    private static IPAddress FromNumber(uint number)
    {
        var bytes = new byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes, number);
        return new IPAddress(bytes);
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        await _loop.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        _cts.Dispose();
    }
}
