using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Samaat.Core.Connections;
using Samaat.Core.Devices;
using Samaat.Handoff;
using Samaat.Handoff.Bluetooth;
using Samaat.Handoff.Discovery;
using Samaat.Handoff.Storage;
using Samaat.Mobile.Runtime;
using Samaat.Mobile.Simulation;
using Samaat.Mobile.ViewModels;
using Samaat.Mobile.Views;
using Samaat.Simulator;

namespace Samaat.Mobile.Tests;

/// <summary>A Bluetooth radio in memory: both devices are in range of each other, and bytes run over loopback.</summary>
internal sealed class FakeRadio(ConcurrentDictionary<string, Action<BluetoothConnection>> air, string address, bool tellsItsAddress) : IBluetoothLink
{
    private string? _blocker;

    public string? Blocker
    {
        get => _blocker;
        set
        {
            _blocker = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public string? OwnAddress => tellsItsAddress ? address : null;

    public IReadOnlyList<BluetoothPeer> KnownComputers { get; set; } = [];

    public event EventHandler? Changed;

    public async Task<Stream> DialAsync(string to, CancellationToken ct)
    {
        if (!air.TryGetValue(to, out var connected))
        {
            throw new IOException("Nobody there.");
        }

        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var client = new TcpClient();
        var accept = listener.AcceptTcpClientAsync(ct);
        await client.ConnectAsync((IPEndPoint)listener.LocalEndpoint, ct);
        connected(new BluetoothConnection((await accept).GetStream(), address));
        return client.GetStream();
    }

    public async Task ListenAsync(Action<BluetoothConnection> connected, CancellationToken ct)
    {
        air[address] = connected;
        try
        {
            await Task.Delay(Timeout.Infinite, ct);
        }
        finally
        {
            air.TryRemove(address, out _);
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>The phone app with a computer it shares no network with: pairing, moving and what the screens say.</summary>
public sealed class BluetoothLinkTests : IAsyncLifetime
{
    private const string BudsPro = "02:00:5E:10:00:01";
    private const string ComputerRadio = "10:00:00:00:00:01";

    private readonly SimulatorDeviceSource _computerDevices = new(TimeSpan.FromHours(1));
    private readonly ConcurrentDictionary<string, Action<BluetoothConnection>> _air = new();
    private readonly FakeRadio _phoneRadio;
    private readonly PhoneLinkHost _computer;
    private readonly MobileRuntime _runtime;
    private readonly MainViewModel _viewModel;
    private readonly Window _window;
    private PairingRequest? _request;

    public BluetoothLinkTests()
    {
        _phoneRadio = new FakeRadio(_air, "20:00:00:00:00:02", tellsItsAddress: false) { KnownComputers = [new BluetoothPeer(ComputerRadio, "Desk PC")] };
        // Two beacon buses: neither hears the other, like two different networks.
        _computer = new PhoneLinkHost(new PeerStore(null),
            new PhoneLinkHostOptions("Desk PC") { BindAddress = IPAddress.Loopback, Port = 0 },
            () => _computerDevices.Devices, new InMemoryBeaconBus().CreateSender(), bluetooth: new FakeRadio(_air, ComputerRadio, tellsItsAddress: true));
        _computer.PairingRequested += (_, r) => _request = r;
        _computer.Start();

        _runtime = SimulatedMobile.Create(new InMemoryBeaconBus().CreateListener(), time: FrozenClock.Instance, bluetooth: _phoneRadio,
            clientOptions: new PhoneLinkClientOptions { RetryMin = TimeSpan.FromMilliseconds(100), RetryMax = TimeSpan.FromMilliseconds(500) });
        _viewModel = new MainViewModel(_runtime);
        _window = new Window { Width = 412, Height = 892, Content = new MainView { DataContext = _viewModel } };
        _window.Show();
    }

    private static async Task UntilAsync(Func<bool> condition, string what)
    {
        var deadline = Environment.TickCount64 + 15_000;
        while (!condition())
        {
            Assert.True(Environment.TickCount64 < deadline, $"Timed out waiting for: {what}");
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task PairsAndMovesBothWays_WithNoSharedWiFi()
    {
        await _viewModel.StartAsync();
        Dispatcher.UIThread.RunJobs();
        _viewModel.ShowComputerCommand.Execute(null);
        var computer = _viewModel.Computer;
        await UntilAsync(() => computer.HasNearby, "the computer from the Bluetooth list");
        Assert.Equal("Desk PC", computer.Nearby[0].Name);
        Assert.Equal("Over Bluetooth", computer.Nearby[0].Detail);
        Assert.True(computer.ShowSearching);

        // The computer hasn't opened pairing yet: it says what to do.
        await computer.Nearby[0].PairCommand.ExecuteAsync(null);
        await UntilAsync(() => computer.HasPairingError, "the reason");
        Assert.Contains("choose Pair a phone", computer.PairingError);

        _computer.OpenPairing();
        await UntilAsync(() => _air.ContainsKey(ComputerRadio), "the computer's Bluetooth service");
        await UntilAsync(() => !computer.IsDialing, "the first try to end");
        await computer.Nearby[0].PairCommand.ExecuteAsync(null);
        await UntilAsync(() => computer.ShowCode && _request is not null, "codes on both sides");
        Assert.Equal(_request!.Code, computer.Code);
        var computerSide = _request.AcceptAsync();
        await computer.ConfirmCommand.ExecuteAsync(null);
        Assert.True(await computerSide);
        await UntilAsync(() => computer.IsPaired && computer.StatusText.StartsWith("Ready over Bluetooth"), "the paired state");
        Assert.False(computer.IsOnline);
        Assert.False(computer.HasLinkError);

        var buds = _viewModel.Devices.Single(d => d.Name.Contains("Pro"));
        await UntilAsync(() => buds.CanSendToComputer || buds.CanBringHere, "the move to be offered");
        Assert.Equal("Ready over Bluetooth. Keep this phone near Desk PC.", buds.ComputerStateText);

        await buds.BringHereCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(buds.ResultIsError, buds.ResultText);
        Assert.Equal("Linked over Bluetooth", buds.ComputerLinkText);
        await UntilAsync(() => buds.CanSendToComputer, "Move to Desk PC");
        await buds.SendToComputerCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(buds.ResultIsError, buds.ResultText);
        Assert.Equal(ConnectionState.Connected, _computerDevices.Devices.Single(d => d.Identity.Details?.Address == BudsPro).Connection);
        await UntilAsync(() => computer.StatusText == "Connected over Bluetooth", "the link's name");
    }

    [AvaloniaFact]
    public async Task BluetoothOff_TheScreensSayIt()
    {
        await _viewModel.StartAsync();
        _computer.OpenPairing();
        await UntilAsync(() => _air.ContainsKey(ComputerRadio), "the computer's Bluetooth service");
        var session = await _runtime.Computer.BeginPairingAsync(_phoneRadio.KnownComputers[0]);
        await UntilAsync(() => _request is not null, "the prompt");
        await Task.WhenAll(_request!.AcceptAsync(), _runtime.Computer.FinishPairingAsync(session, true, bluetooth: ComputerRadio));

        _phoneRadio.Blocker = "Bluetooth is off on the phone.";

        await UntilAsync(() => _viewModel.Computer.StatusText == "Looking for it on this Wi-Fi. Bluetooth is off on the phone.", "the reason");
        var buds = _viewModel.Devices.Single(d => d.Name.Contains("Pro"));
        await UntilAsync(() => buds.ComputerStateText == "Can't reach Desk PC on this Wi-Fi. Bluetooth is off on the phone.", "the reason on the earbuds page");
        Assert.False(buds.CanSendToComputer || buds.CanBringHere);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _window.Close();
        _viewModel.Dispose();
        await _runtime.DisposeAsync();
        await _computer.DisposeAsync();
        await _computerDevices.DisposeAsync();
    }
}
