using System.Collections.Concurrent;
using Android.Bluetooth;
using Android.Bluetooth.LE;
using Android.Content;
using Android.Content.PM;
using Samaat.Core.Diagnostics;
using Samaat.Transport;

namespace Samaat.Platform.Android;

/// <summary>
/// Finds the Bluetooth LE side of paired earbuds that keep their controls on an address of their own (JBL, QCY). The
/// driver decides whether what is found really is the paired pair; this only listens and connects. Unverified on hardware.
/// </summary>
/// <remarks>
/// Android 12 and newer only. Older versions hand out scan results only to apps that may know where the phone is, and
/// Samaat doesn't ask for that: there these models keep the battery level Android itself knows.
/// </remarks>
internal sealed class AndroidLowEnergySearch(Context context)
{
    // What was heard, so a connection goes to the device object Android made for it: that one knows whether the address
    // is a random one, which the address alone doesn't say.
    private readonly ConcurrentDictionary<ulong, BluetoothDevice> _found = new();

    public async Task<IReadOnlyList<LowEnergyAdvert>> ListenAsync(TimeSpan duration, Func<LowEnergyAdvert, bool> enough, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(31)
            || context.CheckSelfPermission(global::Android.Manifest.Permission.BluetoothScan) != Permission.Granted
            || (context.GetSystemService(Context.BluetoothService) as BluetoothManager)?.Adapter is not { IsEnabled: true, BluetoothLeScanner: { } scanner })
        {
            return [];
        }

        // Not disposed: Android can still deliver a result it had queued when the scan was stopped.
        var listener = new Listener(this, enough);
        using var settings = new ScanSettings.Builder().SetScanMode(global::Android.Bluetooth.LE.ScanMode.LowLatency)!.Build();
        try
        {
            // No filter: which model an advert belongs to is the driver's to say. Only while Samaat is on screen does
            // Android run a scan like this one, and at most five are started in half a minute.
            scanner.StartScan(null, settings, listener);
            await Task.WhenAny(listener.Done, Task.Delay(duration, cancellationToken));
        }
        catch (Java.Lang.Exception ex)
        {
            SamaatLog.Info("Bluetooth LE", "Couldn't listen for earbuds nearby", ex);
            return [];
        }
        finally
        {
            Stop(scanner, listener);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return listener.Heard;
    }

    public Task<ILowEnergyLink?> ConnectAsync(LowEnergyAdvert advert) =>
        Task.FromResult<ILowEnergyLink?>(_found.TryGetValue(advert.Address, out var device) ? new AndroidGattClient(context, device) : null);

    /// <summary>"AA:BB:CC:DD:EE:FF" as a number; null for anything else.</summary>
    public static ulong? AddressOf(string? address) =>
        address?.Replace(":", "", StringComparison.Ordinal) is { Length: 12 } hex
            && ulong.TryParse(hex, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : null;

    private static void Stop(BluetoothLeScanner scanner, ScanCallback listener)
    {
        try
        {
            scanner.StopScan(listener);
        }
        catch (Java.Lang.Exception ex)
        {
            // Bluetooth was switched off meanwhile, which stops the scan as well.
            SamaatLog.Info("Bluetooth LE", "Couldn't stop listening", ex);
        }
    }

    private sealed class Listener(AndroidLowEnergySearch owner, Func<LowEnergyAdvert, bool> enough) : ScanCallback
    {
        private readonly Dictionary<ulong, LowEnergyAdvert> _heard = [];
        private readonly TaskCompletionSource _done = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Done => _done.Task;

        public IReadOnlyList<LowEnergyAdvert> Heard
        {
            get
            {
                lock (_heard)
                {
                    return [.. _heard.Values];
                }
            }
        }

        public override void OnScanResult(ScanCallbackType callbackType, ScanResult? result)
        {
            if (result?.Device is not { } device || AddressOf(device.Address) is not { } address)
            {
                return;
            }

            owner._found[address] = device;
            LowEnergyAdvert advert;
            lock (_heard)
            {
                advert = ToAdvert(address, result);
                advert = _heard[address] = _heard.TryGetValue(address, out var earlier) ? earlier.With(advert) : advert;
            }

            if (enough(advert))
            {
                _done.TrySetResult();
            }
        }

        // Too many scans in a short time, or Bluetooth is busy.
        public override void OnScanFailed(ScanFailure errorCode)
        {
            SamaatLog.Info("Bluetooth LE", $"Android refused to listen for earbuds nearby ({errorCode})");
            _done.TrySetResult();
        }

        private static LowEnergyAdvert ToAdvert(ulong address, ScanResult result)
        {
            var record = result.ScanRecord;
            var manufacturer = new Dictionary<ushort, byte[]>();
            if (record?.ManufacturerSpecificData is { } data)
            {
                for (var i = 0; i < data.Size(); i++)
                {
                    if ((byte[]?)data.ValueAt(i) is { } bytes)
                    {
                        manufacturer[(ushort)data.KeyAt(i)] = bytes;
                    }
                }
            }

            var services = (record?.ServiceUuids ?? [])
                .Select(u => Guid.TryParse(u.Uuid?.ToString(), out var id) ? id : Guid.Empty)
                .Where(id => id != Guid.Empty)
                .ToHashSet();

            // RandomAddress is only there for platforms that connect by address; here the device object knows.
            return new LowEnergyAdvert(address, RandomAddress: true, record?.DeviceName is { Length: > 0 } name ? name : null, services, manufacturer, result.Rssi);
        }
    }
}
