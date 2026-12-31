using Samaat.Transport;

namespace Samaat.Platform.Apple;

/// <summary>One Bluetooth output the iPhone is playing through, as AVAudioSession describes it.</summary>
public sealed record RouteOutput(string Uid, string Name);

/// <summary>
/// The iPhone's current audio output. This is all iOS tells an app about headphones: the ones in use now. It has no list of
/// paired ones, no level, and no call to connect or disconnect them.
/// </summary>
public interface IAudioRoute
{
    IReadOnlyList<RouteOutput> BluetoothOutputs { get; }

    /// <summary>The output changed. Any thread.</summary>
    event EventHandler? Changed;
}

/// <summary>Asks the person to connect or disconnect earbuds themselves, since iOS lets no app do it.</summary>
public interface IAudioPrompt
{
    void AskToConnect(string name);

    void AskToDisconnect(string name);

    /// <summary>Takes the request away, because it was done or gave up.</summary>
    void Dismiss();
}

/// <summary>A Bluetooth Low Energy device the iPhone hears or is connected to. iOS hides its address: <paramref name="Id"/> is iOS's own.</summary>
public sealed record BleSighting(string Id, string? Name, byte[]? ManufacturerData, int Rssi, bool IsConnected);

/// <summary>Bluetooth Low Energy, through Core Bluetooth.</summary>
public interface IBleRadio
{
    /// <summary>Why Samaat may not use Bluetooth (not allowed yet, or refused), or null.</summary>
    string? Blocker { get; }

    bool IsOn { get; }

    /// <summary><see cref="Blocker"/> or <see cref="IsOn"/> changed. Any thread.</summary>
    event EventHandler? Changed;

    /// <summary>Devices the iPhone is connected to, then those it hears, until <paramref name="enough"/> says stop or the time is up.</summary>
    Task<IReadOnlyList<BleSighting>> LookAsync(TimeSpan time, Func<IReadOnlyList<BleSighting>, bool> enough, CancellationToken ct);

    /// <summary>Null when the device didn't answer.</summary>
    Task<IBleLink?> ConnectAsync(string id, CancellationToken ct);
}

/// <summary>An open connection to one Bluetooth Low Energy device.</summary>
public interface IBleLink : IGattClient, IDisposable
{
    IReadOnlySet<Guid> ServiceUuids { get; }

    bool IsOpen { get; }

    /// <summary>The device went away. Raised once, not after <see cref="IDisposable.Dispose"/>. Any thread.</summary>
    event EventHandler? Closed;
}
