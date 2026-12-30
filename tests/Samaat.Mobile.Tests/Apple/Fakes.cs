using Samaat.Platform.Apple;
using Samaat.Transport;

namespace Samaat.Mobile.Tests.Apple;

internal sealed class FakeRoute(params RouteOutput[] outputs) : IAudioRoute
{
    public IReadOnlyList<RouteOutput> BluetoothOutputs { get; private set; } = outputs;

    public event EventHandler? Changed;

    public void Play(params RouteOutput[] outputs)
    {
        BluetoothOutputs = outputs;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

internal sealed class FakePrompt : IAudioPrompt
{
    public List<string> Asked { get; } = [];

    public bool IsShown { get; private set; }

    /// <summary>What the person does when asked.</summary>
    public Action? Person { get; set; }

    public void AskToConnect(string name) => Ask($"connect {name}");

    public void AskToDisconnect(string name) => Ask($"disconnect {name}");

    public void Dismiss() => IsShown = false;

    private void Ask(string what)
    {
        Asked.Add(what);
        IsShown = true;
        Person?.Invoke();
    }
}

internal sealed class FakeRadio : IBleRadio
{
    private readonly Dictionary<string, Func<IBleLink?>> _links = [];

    public string? Blocker { get; private set; }

    public bool IsOn { get; private set; } = true;

    public List<BleSighting> Near { get; } = [];

    public int Looks { get; private set; }

    public int Connects { get; private set; }

    public Exception? FailLook { get; set; }

    public event EventHandler? Changed;

    public void Set(bool on, string? blocker = null)
    {
        (IsOn, Blocker) = (on, blocker);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void Add(BleSighting sighting, Func<IBleLink?> link)
    {
        Near.Add(sighting);
        _links[sighting.Id] = link;
    }

    /// <summary>When set, a search takes until this completes.</summary>
    public Task Searching { get; set; } = Task.CompletedTask;

    public async Task<IReadOnlyList<BleSighting>> LookAsync(TimeSpan time, Func<IReadOnlyList<BleSighting>, bool> enough, CancellationToken ct)
    {
        Looks++;
        await Searching.WaitAsync(ct);
        return FailLook is { } ex ? throw ex : [.. Near];
    }

    public Task<IBleLink?> ConnectAsync(string id, CancellationToken ct)
    {
        Connects++;
        return Task.FromResult(_links[id]());
    }
}

/// <summary>A connection to a fake device: its services come from any <see cref="IGattClient"/> fake.</summary>
internal sealed class FakeLink(IGattClient gatt, params Guid[] services) : IBleLink
{
    public IReadOnlySet<Guid> ServiceUuids { get; } = services.ToHashSet();

    public bool IsOpen { get; private set; } = true;

    public bool IsDisposed { get; private set; }

    public event EventHandler? Closed;

    public Task<IReadOnlyList<IGattService>> GetServicesAsync(Guid serviceUuid, CancellationToken cancellationToken = default) =>
        gatt.GetServicesAsync(serviceUuid, cancellationToken);

    public void Drop()
    {
        IsOpen = false;
        Closed?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose() => (IsOpen, IsDisposed) = (false, true);
}

/// <summary>Any services and characteristics, as bytes in and out.</summary>
internal sealed class FakeGatt(params FakeGattService[] services) : IGattClient
{
    public Task<IReadOnlyList<IGattService>> GetServicesAsync(Guid serviceUuid, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<IGattService>>([.. services.Where(s => s.Uuid == serviceUuid)]);
}

internal sealed class FakeGattService(Guid uuid, params FakeGattCharacteristic[] characteristics) : IGattService
{
    public Guid Uuid => uuid;

    public Task<IReadOnlyList<IGattCharacteristic>> GetCharacteristicsAsync(Guid characteristicUuid, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<IGattCharacteristic>>([.. characteristics.Where(c => c.Uuid == characteristicUuid)]);
}

internal sealed class FakeGattCharacteristic(Guid uuid) : IGattCharacteristic
{
    private Action<byte[]>? _subscriber;

    public FakeGattCharacteristic(ushort uuid)
        : this(BluetoothUuid.FromShort(uuid))
    {
    }

    public Guid Uuid { get; } = uuid;

    public byte[]? Value { get; init; }

    public Func<byte[], bool>? OnWrite { get; init; }

    public bool CanRead => Value is not null;

    public bool CanNotify { get; init; }

    public bool CanWrite => OnWrite is not null;

    public Task<bool> WriteAsync(ReadOnlyMemory<byte> data, bool withoutResponse, CancellationToken cancellationToken = default) =>
        Task.FromResult(OnWrite?.Invoke(data.ToArray()) ?? false);

    public Task<byte[]?> ReadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Value);

    public Task<byte[]?> ReadDescriptorAsync(Guid descriptorUuid, CancellationToken cancellationToken = default) => Task.FromResult<byte[]?>(null);

    public Task<IAsyncDisposable> SubscribeAsync(Action<byte[]> onValue, CancellationToken cancellationToken = default)
    {
        _subscriber = onValue;
        return Task.FromResult<IAsyncDisposable>(new End(() => _subscriber = null));
    }

    public void Notify(byte[] value) => _subscriber?.Invoke(value);

    private sealed class End(Action end) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            end();
            return ValueTask.CompletedTask;
        }
    }
}
