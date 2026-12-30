#if SELF_CHECK
using System.Net;
using Avalonia.Threading;
using Samaat.Core.Commands;
using Samaat.Core.Drivers;
using Samaat.Core.Profiles;
using Samaat.Drivers;
using Samaat.Handoff;
using Samaat.Handoff.Discovery;
using Samaat.Handoff.Moving;
using Samaat.Handoff.Protocol;
using Samaat.Handoff.Storage;
using Samaat.Mobile;
using Samaat.Mobile.Simulation;
using Samaat.Mobile.ViewModels;
using Samaat.Platform.Apple;
using Samaat.Simulator;

namespace Samaat.iOS;

/// <summary>
/// What CI can prove on an iPhone simulator that a computer's tests can't: that .NET on iOS has the encryption the
/// computer link needs, sees the network, and finds the catalog and photos inside the app. Results go to Documents/self-check.txt.
/// Only in the simulator build made with SamaatSelfCheck=true.
/// </summary>
internal static class SelfCheck
{
    private static readonly string Results = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "self-check.txt");

    public static void Start()
    {
        Task.Run(RunAsync);
        if (Environment.GetEnvironmentVariable("SAMAAT_PAGE") is { } page)
        {
            DispatcherTimer.RunOnce(() => Open(page), TimeSpan.FromSeconds(4));
        }
    }

    private static void Open(string page)
    {
        var shell = MobileApp.Shell!;
        switch (page)
        {
            case "computer":
                shell.ShowComputerCommand.Execute(null);
                break;
            case "settings":
                shell.ShowSettingsCommand.Execute(null);
                break;
            case "device":
                shell.OpenCommand.Execute(shell.Devices[0]);
                break;
        }
    }

    private static async Task RunAsync()
    {
        var lines = new List<string>();
        async Task Check(string what, Func<Task<string>> check)
        {
            string line;
            try
            {
                line = $"PASS {what}: {await check()}";
            }
            catch (Exception ex)
            {
                line = $"FAIL {what}: {ex}";
            }

            Console.WriteLine($"Samaat self-check: {line}");
            lines.Add(line);
        }

        await Check("pairing and an encrypted link", PairAndMoveAsync);
        await Check("the catalog, profiles and photos in the app", () =>
        {
            var entry = BuiltInDrivers.CreateRegistry(IosHost.Devices).Resolve(new DeviceSignals("ParadoX-E", VendorId: 0x05D6, ProductId: 0x000A));
            var profile = DeviceProfileDb.Load(IosHost.Devices).Match(new Core.Devices.DeviceIdentity("x", "ParadoX-E",
                Details: new Core.Devices.DeviceDetails { VendorId = 0x05D6, ProductId = 0x000A }));
            var photos = Directory.GetFiles(IosHost.Devices, "*.png", SearchOption.AllDirectories);
            using var bitmap = new Avalonia.Media.Imaging.Bitmap(photos.First(p => p.EndsWith("paradox-e.png", StringComparison.Ordinal)));
            return entry.Kind == DriverResolutionKind.Driver && profile is not null && bitmap.PixelSize.Width > 0
                ? Task.FromResult($"{entry.Description}; {photos.Length} photos")
                : throw new InvalidOperationException($"{entry.Kind}, profile {profile?.Id}");
        });
        await Check("the network to look for a computer on", () =>
        {
            var targets = NetworkSweep.Targets(LocalNetwork.Interfaces());
            return targets.Count > 0 ? Task.FromResult($"{targets.Count} addresses") : throw new InvalidOperationException(
                string.Join(", ", LocalNetwork.Interfaces().Select(i => $"{i.Address}/{i.Mask}")));
        });
        await File.WriteAllLinesAsync(Results, lines);
    }

    /// <summary>The whole computer link inside one app: pair by code, connect, and move simulated earbuds over.</summary>
    private static async Task<string> PairAndMoveAsync()
    {
        var there = new SimulatorDeviceSource(TimeSpan.FromSeconds(2));
        var here = new SimulatorDeviceSource(TimeSpan.FromSeconds(2));
        foreach (var device in here.Devices)
        {
            device.SetConnected(false);
        }

        await using var computer = new PhoneLinkHost(new PeerStore(null), new PhoneLinkHostOptions("Self-check") { BindAddress = IPAddress.Loopback, Port = 0 },
            () => there.Devices, new InMemoryBeaconBus().CreateSender());
        var asked = new TaskCompletionSource<PairingRequest>();
        computer.PairingRequested += (_, r) => asked.TrySetResult(r);
        computer.Start();
        computer.OpenPairing();
        await using var phone = new PhoneLinkClient(new PeerStore(null), "iPhone", new PhoneAgent(new SimulatedPhoneAudio(here.Devices)), new InMemoryBeaconBus().CreateListener());
        phone.Start();

        var endpoint = new IPEndPoint(IPAddress.Loopback, computer.Port!.Value);
        var session = await phone.BeginPairingAsync(endpoint);
        var request = await asked.Task.WaitAsync(TimeSpan.FromSeconds(10));
        if (request.Code != session.Code)
        {
            throw new InvalidOperationException($"The codes differ: {request.Code} and {session.Code}");
        }

        var accepted = request.AcceptAsync();
        if (!await phone.FinishPairingAsync(session, true, endpoint: endpoint) || !await accepted)
        {
            throw new InvalidOperationException("The pairing didn't finish.");
        }

        for (var i = 0; i < 100 && phone.State != ComputerLinkState.Online; i++)
        {
            await Task.Delay(100);
        }

        var moved = await phone.RequestMoveAsync(there.Devices[0].Identity.Details!.Address!, HandoffDirection.ToPhone);
        return moved.Succeeded ? moved.Message : throw new InvalidOperationException($"{phone.State}: {moved.Outcome}: {moved.Message}");
    }
}
#endif
