using Android.Bluetooth;
using Android.Content;
using Samaat.Handoff.Bluetooth;
using Samaat.Handoff.Moving;

namespace Samaat.Platform.Android;

/// <summary>
/// The phone link straight over Bluetooth on Android. The phone offers Samaat's own RFCOMM service and dials the
/// computer's. The sockets ask for no Android pairing: Samaat's pairing decides who may talk, and encrypts what they say.
/// It never searches for devices. Unverified on hardware.
/// </summary>
public sealed class AndroidBluetoothLink : IBluetoothLink
{
    private readonly BluetoothAdapter? _adapter;
    private readonly IPhoneAudioLink _audio;

    /// <param name="audio">Knows whether Bluetooth is on and allowed, and says when that changes.</param>
    public AndroidBluetoothLink(Context context, IPhoneAudioLink audio)
    {
        _adapter = ((context.ApplicationContext ?? context).GetSystemService(Context.BluetoothService) as BluetoothManager)?.Adapter;
        _audio = audio;
        _audio.Changed += OnAudioChanged;
    }

    public string? Blocker => _audio.Blocker ?? (_audio.IsBluetoothOn ? null : "Bluetooth is off on the phone.");

    /// <summary>Android gives apps a made-up address in place of the phone's own, so the computer learns it from the first connection.</summary>
    public string? OwnAddress => null;

    public IReadOnlyList<BluetoothPeer> KnownComputers =>
        Blocker is null && _adapter?.BondedDevices is { } bonded
            ? [.. bonded
                .Where(d => d.BluetoothClass?.MajorDeviceClass == MajorDeviceClass.Computer && d.Address is { Length: > 0 })
                .Select(d => new BluetoothPeer(d.Address!, AndroidPhoneAudio.DisplayName(d)))]
            : [];

    public event EventHandler? Changed;

    public async Task<Stream> DialAsync(string address, CancellationToken ct)
    {
        if (Blocker is { } blocker)
        {
            throw new IOException(blocker);
        }

        BluetoothSocket? socket = null;
        try
        {
            socket = _adapter!.GetRemoteDevice(address)?.CreateInsecureRfcommSocketToServiceRecord(Id(SamaatBluetooth.ComputerService))
                ?? throw new IOException("Android didn't open a Bluetooth socket.");
            // Connect blocks; closing the socket is the only way to abandon it.
            using (ct.Register(() => CloseQuietly(socket)))
            {
                await Task.Run(socket.Connect, CancellationToken.None);
            }

            ct.ThrowIfCancellationRequested();
            return new SocketStream(socket);
        }
        catch (Exception ex)
        {
            CloseQuietly(socket);
            ct.ThrowIfCancellationRequested();
            throw ex as IOException ?? new IOException("The Bluetooth connection didn't open.", ex);
        }
    }

    public async Task ListenAsync(Action<BluetoothConnection> connected, CancellationToken ct)
    {
        BluetoothServerSocket server;
        try
        {
            server = _adapter?.ListenUsingInsecureRfcommWithServiceRecord(SamaatBluetooth.ServiceName, Id(SamaatBluetooth.PhoneService))
                ?? throw new IOException("Android didn't open a Bluetooth service.");
        }
        catch (Exception ex) when (ex is not IOException)
        {
            throw new IOException("Android couldn't offer Samaat's Bluetooth service.", ex);
        }

        using var stop = ct.Register(() => CloseQuietly(server));
        try
        {
            while (!ct.IsCancellationRequested)
            {
                // Waits without using the radio; ends when the server socket closes or Bluetooth is turned off.
                var socket = await Task.Run(() => server.Accept(), CancellationToken.None);
                if (socket is null)
                {
                    continue;
                }

                if (socket.RemoteDevice?.Address is { Length: > 0 } remote)
                {
                    connected(new BluetoothConnection(new SocketStream(socket), remote));
                }
                else
                {
                    CloseQuietly(socket);
                }
            }
        }
        catch (Exception ex)
        {
            ct.ThrowIfCancellationRequested();
            throw new IOException("Samaat's Bluetooth service on the phone ended.", ex);
        }
        finally
        {
            CloseQuietly(server);
        }
    }

    private static Java.Util.UUID Id(Guid service) => Java.Util.UUID.FromString(service.ToString())!;

    private static void CloseQuietly(Java.IO.ICloseable? socket)
    {
        try
        {
            socket?.Close();
        }
        catch (Exception)
        {
            // Already closed.
        }
    }

    private void OnAudioChanged(object? sender, EventArgs e) => Changed?.Invoke(this, EventArgs.Empty);

    public ValueTask DisposeAsync()
    {
        _audio.Changed -= OnAudioChanged;
        return ValueTask.CompletedTask;
    }

    /// <summary>
    /// An Android Bluetooth socket as one two-way stream. Reading and writing go to separate streams underneath, so a
    /// waiting read never holds up a write. Closing it ends a waiting read.
    /// </summary>
    private sealed class SocketStream(BluetoothSocket socket) : Stream
    {
        private readonly Stream _input = socket.InputStream ?? throw new IOException("The Bluetooth socket has no input.");
        private readonly Stream _output = socket.OutputStream ?? throw new IOException("The Bluetooth socket has no output.");

        public override bool CanRead => true;

        public override bool CanWrite => true;

        public override bool CanSeek => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var chunk = new byte[buffer.Length];
            // -1 is Java's end of stream; .NET's is 0.
            var count = Math.Max(0, await Guarded(() => _input.Read(chunk, 0, chunk.Length)).WaitAsync(cancellationToken));
            chunk.AsMemory(0, count).CopyTo(buffer);
            return count;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var bytes = buffer.ToArray();
            await Guarded(() =>
            {
                _output.Write(bytes, 0, bytes.Length);
                _output.Flush();
                return 0;
            });
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        private static Task<int> Guarded(Func<int> work) => Task.Run(() =>
        {
            try
            {
                return work();
            }
            catch (Exception ex) when (ex is not IOException)
            {
                throw new IOException("The Bluetooth connection dropped.", ex);
            }
        });

        public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => Math.Max(0, _input.Read(buffer, offset, count));

        public override void Write(byte[] buffer, int offset, int count) => _output.Write(buffer, offset, count);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                CloseQuietly(socket);
            }

            base.Dispose(disposing);
        }
    }
}
