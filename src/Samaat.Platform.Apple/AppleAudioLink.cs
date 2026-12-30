using Samaat.Core.Commands;
using Samaat.Handoff.Moving;

namespace Samaat.Platform.Apple;

/// <summary>Earbuds on this iPhone: in use now, or seen before.</summary>
public sealed record AppleEarbud(string Id, string Name, string? Address, bool Connected);

/// <summary>
/// The iPhone's earbuds, from its audio output. iOS lets no app connect or disconnect headphones, so both ask the person
/// and are confirmed only when the iPhone's output really changed.
/// </summary>
public sealed class AppleAudioLink : IPhoneAudioLink, IDisposable
{
    // The route notification is the usual way a change arrives; looking again covers one that iOS didn't send.
    private static readonly TimeSpan Look = TimeSpan.FromSeconds(1);

    private readonly IAudioRoute _route;
    private readonly IBleRadio _radio;
    private readonly IAudioPrompt _prompt;
    private readonly KnownEarbuds _known;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _asking = new(1, 1);

    public AppleAudioLink(IAudioRoute route, IBleRadio radio, IAudioPrompt prompt, KnownEarbuds known, TimeProvider? time = null)
    {
        _route = route;
        _radio = radio;
        _prompt = prompt;
        _known = known;
        _time = time ?? TimeProvider.System;
        _route.Changed += OnChanged;
        _radio.Changed += OnRadioChanged;
        Remember();
    }

    public bool IsBluetoothOn => _radio.IsOn;

    public string? Blocker => _radio.Blocker;

    /// <summary>In use now first, then the ones seen before.</summary>
    public IReadOnlyList<AppleEarbud> Earbuds
    {
        get
        {
            var connected = Connected();
            return [.. connected.Select(e => new AppleEarbud(e.Id, e.Name, e.Address, true)),
                .. _known.All.Where(k => connected.All(c => c.Id != k.Id)).Select(k => new AppleEarbud(k.Id, k.Name, k.Address, false))];
        }
    }

    /// <summary>The ones with an address, which is how the computer knows them.</summary>
    public IReadOnlyList<PhoneAudioDevice> Devices =>
        [.. Earbuds.Where(e => e.Address is not null).Select(e => new PhoneAudioDevice(e.Address!, e.Name, e.Connected))];

    public event EventHandler? Changed;

    public bool IsConnected(string id) => Connected().Any(e => e.Id == id);

    /// <summary>Looks at the output again (Samaat came back on screen).</summary>
    public void Refresh() => OnChanged(this, EventArgs.Empty);

    public Task<CommandResult> ConnectAsync(string address, TimeSpan timeout, CancellationToken ct) => AskAsync(address, true, timeout, ct);

    public Task<CommandResult> DisconnectAsync(string address, TimeSpan timeout, CancellationToken ct) => AskAsync(address, false, timeout, ct);

    private async Task<CommandResult> AskAsync(string address, bool connect, TimeSpan timeout, CancellationToken ct)
    {
        if (Find(address) is not { } earbud)
        {
            return CommandResult.Rejected("This iPhone hasn't used these earbuds while Samaat was open. Connect them in Settings, Bluetooth, once.");
        }

        if (earbud.Connected == connect)
        {
            return CommandResult.Confirmed;
        }

        if (!IsBluetoothOn)
        {
            return CommandResult.Rejected("Bluetooth is off on the iPhone.");
        }

        // One request on screen at a time: a second would replace the first and leave it waiting.
        if (!await _asking.WaitAsync(TimeSpan.Zero, ct))
        {
            return CommandResult.Rejected("Finish the request that's on the iPhone's screen first.");
        }

        try
        {
            if (connect)
            {
                _prompt.AskToConnect(earbud.Name);
            }
            else
            {
                _prompt.AskToDisconnect(earbud.Name);
            }

            return await WaitForAsync(address, connect, timeout, ct)
                ? CommandResult.Confirmed
                : CommandResult.Rejected(connect
                    ? $"{earbud.Name} didn't connect to the iPhone. Apple lets only you connect them, in Control Centre or Settings."
                    : $"{earbud.Name} are still connected to the iPhone. Apple lets only you disconnect them, in Control Centre or Settings.");
        }
        finally
        {
            _prompt.Dismiss();
            _asking.Release();
        }
    }

    private async Task<bool> WaitForAsync(string address, bool connected, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = _time.GetTimestamp();
        while (Find(address)?.Connected != connected)
        {
            if (_time.GetElapsedTime(deadline) >= timeout)
            {
                return false;
            }

            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnRoute(object? sender, EventArgs e) => changed.TrySetResult();
            _route.Changed += OnRoute;
            try
            {
                await Task.WhenAny(changed.Task, Task.Delay(Look, _time, ct));
                ct.ThrowIfCancellationRequested();
            }
            finally
            {
                _route.Changed -= OnRoute;
            }
        }

        return true;
    }

    private AppleEarbud? Find(string address) =>
        Earbuds.FirstOrDefault(e => e.Address is { } a && Same(a, address));

    private static bool Same(string a, string b) =>
        string.Equals(a.Replace(":", "", StringComparison.Ordinal), b.Replace(":", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase);

    private List<KnownEarbud> Connected() =>
        [.. _route.BluetoothOutputs
            .Select(o => RouteAddress.Parse(o.Uid) is { } address
                ? new KnownEarbud(address, o.Name, address, _time.GetUtcNow())
                : new KnownEarbud(o.Uid, o.Name, null, _time.GetUtcNow()))
            .DistinctBy(e => e.Id)];

    private void Remember()
    {
        foreach (var earbud in Connected())
        {
            _known.Saw(earbud);
        }
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        Remember();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnRadioChanged(object? sender, EventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        _route.Changed -= OnChanged;
        _radio.Changed -= OnRadioChanged;
    }
}
