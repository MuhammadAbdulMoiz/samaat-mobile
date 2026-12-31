using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Samaat.Core.Battery;
using Samaat.Core.Commands;
using Samaat.Core.Connections;
using Samaat.Core.Devices;
using Samaat.Core.Equalizer;
using Samaat.Core.NoiseControl;
using Samaat.Core.Profiles;
using Avalonia.Media.Imaging;
using Samaat.Handoff.Protocol;
using Samaat.Mobile.Runtime;

namespace Samaat.Mobile.ViewModels;

/// <summary>One pair of earbuds on the phone: the list row and the device page.</summary>
public sealed partial class DeviceItemViewModel : ObservableObject, IDisposable
{
    private readonly MobileRuntime _runtime;
    private readonly Action<Action> _post;
    private readonly Action<string> _onMessage;
    private readonly Action _openComputer;
    private readonly Action? _openDiagnostics;
    private readonly IBatteryFeature? _battery;
    private readonly INoiseControlFeature? _noise;
    private readonly IEqualizerFeature? _eq;
    private readonly DeviceProfile? _profile;
    private string? _lookChoice;
    private ResolvedLook? _look;
    private IReadOnlyList<Bitmap> _partBitmaps = [];

    public DeviceItemViewModel(IEarbudDevice device, MobileRuntime runtime, Action<Action> post, Action<string> onMessage, Action openComputer, Action? openDiagnostics = null)
    {
        Device = device;
        _runtime = runtime;
        _post = post;
        _onMessage = onMessage;
        _openComputer = openComputer;
        _openDiagnostics = openDiagnostics;
        _multipoint = device.GetFeature<IMultipointFeature>();
        Address = device.Identity.Details?.Address is { } a ? MessageCodec.NormalizeAddress(a) : null;
        _battery = device.GetFeature<IBatteryFeature>();
        _noise = device.GetFeature<INoiseControlFeature>();
        _eq = device.GetFeature<IEqualizerFeature>();
        _profile = runtime.Profiles.Match(device.Identity);
        _lookChoice = runtime.Looks.Get(device.Identity.Id);

        device.ConnectionChanged += OnChanged;
        _runtime.Computer.Changed += OnChanged;
        _runtime.Computer.Progress += OnProgress;
        _runtime.Alerts.Changed += OnAlertPolicyChanged;
        if (_multipoint is not null)
        {
            _multipoint.Changed += OnMultipointChanged;
        }

        if (_battery is not null)
        {
            _battery.Changed += OnBatteryChanged;
        }

        if (_noise is not null)
        {
            _noise.Changed += OnNoiseChanged;
        }

        if (_eq is not null)
        {
            _eq.Changed += OnEqChanged;
        }

        Refresh();
        RefreshBattery();
        RefreshNoise();
        RefreshEq();
        _seenBefore = true;
    }

    public IEarbudDevice Device { get; }

    public string? Address { get; }

    public string Name => Device.Identity.Name;

    public string AccessibleText => $"{Name}, {ConnectionText}, battery {SummaryText}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError), nameof(CardErrorText), nameof(HasCardError))]
    public partial string? ErrorText { get; set; }

    public bool HasError => ErrorText is not null;

    /// <summary>On the list a card has room for one: the newest thing that didn't work, wherever its page would say so.</summary>
    public string? CardErrorText => NoiseError ?? LinkError ?? ErrorText;

    public bool HasCardError => CardErrorText is not null;

    private void OnChanged(object? sender, EventArgs e) => _post(Refresh);

    private void OnBatteryChanged(object? sender, BatteryState e) => _post(RefreshBattery);

    private void OnAlertPolicyChanged(object? sender, EventArgs e) => _post(RefreshBattery);

    private void OnNoiseChanged(object? sender, NoiseControlState e) => _post(OnNoiseReported);

    private void OnEqChanged(object? sender, int? e) => _post(RefreshEq);

    private void Refresh()
    {
        var wasConnected = IsConnected;
        IsConnected = Device.Connection == ConnectionState.Connected;
        if (IsConnected != wasConnected)
        {
            if (!IsConnected)
            {
                DropNoiseChoice();
            }

            RefreshNoise();
            OnPropertyChanged(nameof(NoiseUnavailableTitle));
            OnPropertyChanged(nameof(NoiseUnavailableText));
            RefreshBattery(); // the same numbers read differently once they're only the last ones seen
        }

        ConnectionText = Device.Connection switch
        {
            ConnectionState.Connected => "Connected to this phone",
            ConnectionState.Connecting => "Connecting…",
            _ => "Not connected to this phone",
        };

        ShortConnectionText = Device.Connection switch
        {
            ConnectionState.Connected => "Connected",
            ConnectionState.Connecting => "Connecting…",
            _ => "Not connected",
        };

        ApplyComputerState();
        ApplyHosts();
    }

    public void Dispose()
    {
        _justConnected?.Dispose();
        _leftPlace?.Dispose();
        _rightPlace?.Dispose();
        ArtworkImage?.Dispose();
        foreach (var bitmap in _partBitmaps)
        {
            bitmap.Dispose();
        }

        Device.ConnectionChanged -= OnChanged;
        _runtime.Computer.Changed -= OnChanged;
        _runtime.Computer.Progress -= OnProgress;
        _runtime.Alerts.Changed -= OnAlertPolicyChanged;
        if (_multipoint is not null)
        {
            _multipoint.Changed -= OnMultipointChanged;
        }

        if (_battery is not null)
        {
            _battery.Changed -= OnBatteryChanged;
        }

        if (_noise is not null)
        {
            _noise.Changed -= OnNoiseChanged;
        }

        if (_eq is not null)
        {
            _eq.Changed -= OnEqChanged;
        }
    }
}
