using System.Collections.Concurrent;
using System.Net;
using Samaat.Handoff;
using Samaat.Handoff.Discovery;
using Samaat.Handoff.Moving;
using Samaat.Handoff.Storage;
using Samaat.Platform.Apple;

namespace Samaat.Mobile.Tests.Apple;

public sealed class NetworkSweepTests
{
    private static (IPAddress, IPAddress) Net(string address, string mask) => (IPAddress.Parse(address), IPAddress.Parse(mask));

    [Fact]
    public void ItKnocksOnTheWholeSubnet_ExceptItsOwnAddress()
    {
        var targets = NetworkSweep.Targets([Net("192.168.1.20", "255.255.255.0")]);

        Assert.Equal(253, targets.Count);
        Assert.Contains(IPAddress.Parse("192.168.1.1"), targets);
        Assert.Contains(IPAddress.Parse("192.168.1.254"), targets);
        Assert.DoesNotContain(IPAddress.Parse("192.168.1.20"), targets);
        Assert.DoesNotContain(IPAddress.Parse("192.168.1.255"), targets);
    }

    [Theory]
    [InlineData("10.0.5.9", "255.255.0.0", 253)] // a large network: only the nearest 254
    [InlineData("172.20.10.2", "255.255.255.240", 13)] // a personal hotspot
    [InlineData("100.64.3.4", "255.255.255.0", 0)] // the mobile network
    [InlineData("8.8.8.8", "255.255.255.0", 0)]
    [InlineData("10.8.0.2", "255.255.255.255", 0)] // a VPN
    public void ItNeverLeavesTheHomeNetwork(string address, string mask, int count) =>
        Assert.Equal(count, NetworkSweep.Targets([Net(address, mask)]).Count);

    [Fact]
    public async Task AComputerWaitingToPair_IsFound_AndPairsByTheSameCode()
    {
        // The real computer side on loopback, which stands in for the Wi-Fi: 127.0.0.x isn't private, so the test names its neighbour.
        await using var computer = new PhoneLinkHost(new PeerStore(null),
            new PhoneLinkHostOptions("Desk PC") { BindAddress = IPAddress.Loopback, Port = 0 }, () => [], new InMemoryBeaconBus().CreateSender());
        PairingRequest? request = null;
        computer.PairingRequested += (_, r) => request = r;
        computer.Start();
        computer.OpenPairing();

        await using var sweep = new NetworkSweep(() => true, () => [Net("127.0.0.1", "255.0.0.0")], computer.Port!.Value);
        Assert.False(await Hears(sweep)); // loopback is refused as a network to sweep

        var link = new Simulation.SimulatedPhoneAudio([]);
        await using var client = new PhoneLinkClient(new PeerStore(null), "iPhone", new PhoneAgent(link), new InMemoryBeaconBus().CreateListener());
        var session = await client.BeginPairingAsync(new IPEndPoint(IPAddress.Loopback, computer.Port!.Value));
        for (var i = 0; i < 100 && request is null; i++)
        {
            await Task.Delay(20);
        }

        Assert.Equal(request!.Code, session.Code);
        Assert.Equal("Desk PC", session.PeerName); // the name the found "Computer at …" gets on screen
        await client.FinishPairingAsync(session, false);
    }

    private static async Task<bool> Hears(NetworkSweep sweep)
    {
        var heard = false;
        sweep.Heard += (_, _) => heard = true;
        await sweep.SweepAsync(CancellationToken.None);
        return heard;
    }

    [Fact]
    public async Task ARealSweep_FindsAListeningNeighbour_AndNobodyElse()
    {
        var own = LocalNetwork.Interfaces().FirstOrDefault(i => NetworkSweep.Targets([i]).Count > 0);
        if (own.Address is null)
        {
            return; // no private network on this machine
        }

        // Listens on this machine's address and sweeps as if from the next one.
        var bytes = own.Address.GetAddressBytes();
        bytes[3] = (byte)(bytes[3] == 1 ? 2 : bytes[3] - 1);
        await using var computer = new PhoneLinkHost(new PeerStore(null),
            new PhoneLinkHostOptions("Desk PC") { BindAddress = own.Address, Port = 0 }, () => [], new InMemoryBeaconBus().CreateSender());
        computer.Start();
        computer.OpenPairing();
        await using var sweep = new NetworkSweep(() => true, () => [(new IPAddress(bytes), IPAddress.Parse("255.255.255.0"))], computer.Port!.Value);
        var heard = new ConcurrentBag<HeardBeacon>();
        sweep.Heard += (_, h) => heard.Add(h);

        await sweep.SweepAsync(CancellationToken.None);

        var found = Assert.Single(heard);
        Assert.Equal(own.Address, found.Endpoint.Address);
        Assert.True(found.Beacon.Pairing);
        Assert.Equal($"Computer at {own.Address}", found.Beacon.Name);
    }

    [Fact]
    public async Task ItKnocksOnlyWhileSomeoneLooks()
    {
        var asked = 0;
        await using var sweep = new NetworkSweep(() => false, () =>
        {
            asked++;
            return [];
        });

        sweep.Start();
        await Task.Delay(700);

        Assert.Equal(0, asked);
    }
}
