using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Samaat.Core.Devices;
using Samaat.Mobile.Diagnostics;
using Samaat.Mobile.Runtime;

namespace Samaat.Mobile.ViewModels;

/// <summary>A page change, as the phone's own apps show it: into a page, back out of it, or across to another tab.</summary>
public enum PageMove
{
    Across,
    Deeper,
    Back,
}

public enum MobileTab
{
    Earbuds,
    Computer,
    Settings,
}

/// <summary>The phone app's shell: three tabs (earbuds, computer, settings), a device page, a banner for blockers and short messages.</summary>
public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    public static readonly TimeSpan MessageLifetime = TimeSpan.FromSeconds(6);

    private readonly MobileRuntime _runtime;
    private readonly Action<Action> _post;
    private ITimer? _messageTimer;

    public MainViewModel(MobileRuntime runtime, Action<Action>? post = null)
    {
        _runtime = runtime;
        Help = new(runtime.Platform.Words.Help);
        _post = post ?? (a => Dispatcher.UIThread.Post(a));
        Computer = new ComputerViewModel(runtime, _post, ShowMessage);
        Settings = new SettingsViewModel(runtime.Settings, ThemePolicy.Apply, AccentPalette.Apply, runtime.Alerts, runtime.Platform.RequestNotificationPermissionAsync, _post, runtime.Platform.Words);
        _runtime.Registry.DevicesChanged += (_, _) => _post(SyncDevices);
        _runtime.Audio.Changed += (_, _) => _post(RefreshBanner);
        Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.ReduceMotion))
            {
                ReduceMotion = Settings.ReduceMotion;
            }
        };
        SyncDevices();
        RefreshBanner();
        RefreshMotion();
        ReduceMotion = Settings.ReduceMotion;
    }

    /// <summary>No animations, because the phone or the person asked: pages switch at once, and nothing glides or shrinks.</summary>
    [ObservableProperty]
    public partial bool ReduceMotion { get; set; }

    /// <summary>Reads the phone's animation setting again (the Android activity calls this on resume).</summary>
    public void RefreshMotion() => Settings.FollowPhoneMotion(_runtime.Platform.PrefersReducedMotion);

    /// <summary>Which way the last page change went, so a page opens from the side it lies on and leaves the way it came.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGoingDeeper), nameof(IsGoingBack))]
    public partial PageMove LastMove { get; private set; }

    public bool IsGoingDeeper => LastMove == PageMove.Deeper;

    public bool IsGoingBack => LastMove == PageMove.Back;

    /// <summary>Asks for notification permission again if it is on and the phone had no screen to ask from (the activity calls this on resume).</summary>
    public void CheckNotificationPermission() => Settings.CheckNotificationPermission();

    public ComputerViewModel Computer { get; }

    public SettingsViewModel Settings { get; }

    public ObservableCollection<DeviceItemViewModel> Devices { get; } = [];

    public bool HasDevices => Devices.Count > 0;

    public bool ShowEmpty => IsEarbuds && SelectedDevice is null && !HasDevices && !HasBanner && !IsLooking && !IsHelpOpen;

    /// <summary>The first look for earbuds is under way: the list's outline, instead of saying there are none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowEmpty), nameof(ShowLooking))]
    public partial bool IsLooking { get; private set; }

    public bool ShowLooking => IsLooking && IsEarbuds && SelectedDevice is null && !HasDevices && !HasBanner && !IsHelpOpen;

    public string EmptyText => _runtime.Platform.Words.NoEarbuds;

    public IReadOnlyList<GuideStep> EmptySteps => _runtime.Platform.Words.EarbudSteps;

    public string OpenSettingsText => _runtime.Platform.Words.OpenSettings;

    /// <summary>Nothing to list because Bluetooth is off or not allowed: the page itself says so, instead of a strip over nothing.</summary>
    public bool ShowBlocked => IsEarbuds && SelectedDevice is null && !HasDevices && HasBanner && !IsHelpOpen;

    /// <summary>The same words as the strip, set as a heading.</summary>
    public string? BlockedText => BannerText?.TrimEnd('.');

    public string BlockedHint => _runtime.Audio.Blocker is null ? "Turn it on to see your earbuds here" : "Your earbuds show up here after that";

    public bool ShowBanner => HasBanner && !ShowBlocked;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEarbuds), nameof(IsComputer), nameof(IsSettings), nameof(ShowLooking), nameof(ShowHelp), nameof(ShowComputerPage), nameof(ShowSettingsPage), nameof(ShowDeviceList), nameof(ShowDevice), nameof(ShowDiagnostics), nameof(ShowEmpty), nameof(ShowBlocked), nameof(ShowBanner), nameof(Title), nameof(HasLongTitle), nameof(CanGoBack), nameof(CanOpenHelp), nameof(ShowBrand))]
    public partial MobileTab Tab { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowDeviceList), nameof(ShowDevice), nameof(ShowDiagnostics), nameof(ShowLooking), nameof(ShowEmpty), nameof(ShowBlocked), nameof(ShowBanner), nameof(Title), nameof(HasLongTitle), nameof(CanGoBack), nameof(CanOpenHelp), nameof(ShowBrand))]
    public partial DeviceItemViewModel? SelectedDevice { get; set; }

    partial void OnSelectedDeviceChanged(DeviceItemViewModel? oldValue, DeviceItemViewModel? newValue)
    {
        oldValue?.LeavePage();
        newValue?.OpenPage();
    }

    public bool IsEarbuds => Tab == MobileTab.Earbuds;

    public bool IsComputer => Tab == MobileTab.Computer;

    public bool IsSettings => Tab == MobileTab.Settings;

    public bool ShowDeviceList => IsEarbuds && SelectedDevice is null && HasDevices && !IsHelpOpen;

    public bool ShowDevice => IsEarbuds && SelectedDevice is not null && Diagnostics is null;

    public bool ShowDiagnostics => IsEarbuds && Diagnostics is not null;

    public bool CanGoBack => ShowDevice || ShowDiagnostics || ShowHelp;

    /// <summary>The brand mark sits beside "Samaat" on the home screen only, as in the desktop sidebar.</summary>
    public bool ShowBrand => IsEarbuds && SelectedDevice is null && !IsHelpOpen;

    /// <summary>A name that would fill the header with four lines is set smaller, so the page under it stays in view.</summary>
    public bool HasLongTitle => Title.Length > 24;

    public string Title => ShowHelp ? "Help" : ShowDiagnostics ? "Diagnostics" : ShowDevice ? SelectedDevice!.Name : IsComputer ? "Computer" : IsSettings ? "Settings" : "Samaat";

    /// <summary>Something stops Samaat working (a permission, Bluetooth off), with a button that fixes it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBanner), nameof(BlockedText), nameof(BlockedHint), nameof(ShowLooking), nameof(ShowEmpty), nameof(ShowBlocked), nameof(ShowBanner))]
    public partial string? BannerText { get; set; }

    [ObservableProperty]
    public partial string BannerAction { get; set; } = "";

    public bool HasBanner => BannerText is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    public partial string? Message { get; set; }

    public bool HasMessage => Message is not null;

    /// <summary>Starts without waiting (the app's entry point): a failure is logged and shown, never lost.</summary>
    public void Start() =>
        StartAsync().Observe("Starting the phone app",
            _ => _post(() => ShowMessage("Samaat couldn't start everything. Close and reopen the app to try again.")));

    public async Task StartAsync()
    {
        // Asks only for what is missing. After an update that can be a permission Android grants without a question.
        await _runtime.Platform.RequestPermissionsAsync();
        _runtime.Platform.KeepLinkAlive(true);
        IsLooking = true;
        try
        {
            await _runtime.StartAsync();
        }
        finally
        {
            // Posted, like the devices it found, so the list and not "none" is what replaces the outline.
            _post(() => IsLooking = false);
        }

        RefreshBanner();
        RefreshMotion();
    }

    [RelayCommand]
    private void ShowEarbuds()
    {
        // The Earbuds key also leaves a device page, which is a step back, not across.
        LastMove = Tab == MobileTab.Earbuds ? PageMove.Back : PageMove.Across;
        IsHelpOpen = false;
        Tab = MobileTab.Earbuds;
        SelectedDevice = null;
    }

    [RelayCommand]
    private void ShowComputer() => GoAcross(MobileTab.Computer);

    [RelayCommand]
    private void ShowSettings() => GoAcross(MobileTab.Settings);

    private void GoAcross(MobileTab tab)
    {
        SelectedDevice?.CloseLinkSheet();
        LastMove = PageMove.Across;
        IsHelpOpen = false;
        Tab = tab;
    }

    [RelayCommand]
    private void Open(DeviceItemViewModel device)
    {
        LastMove = PageMove.Deeper;
        Tab = MobileTab.Earbuds;
        SelectedDevice = device;
    }

    /// <summary>Back from a device page. Returns false when there is nowhere to go back to (Android then leaves the app).</summary>
    public bool GoBack()
    {
        if (SelectedDevice is { IsLinkSheetOpen: true } device && ShowDevice)
        {
            device.CloseLinkSheet();
            return true;
        }

        LastMove = CanGoBack ? PageMove.Back : PageMove.Across;
        if (IsHelpOpen)
        {
            IsHelpOpen = false;
            return true;
        }

        if (Diagnostics is not null)
        {
            CloseDiagnostics();
            return true;
        }

        if (SelectedDevice is not null)
        {
            SelectedDevice = null;
            return true;
        }

        if (Tab != MobileTab.Earbuds)
        {
            Tab = MobileTab.Earbuds;
            return true;
        }

        return false;
    }

    [RelayCommand]
    private void Back() => GoBack();

    [RelayCommand]
    private async Task FixBannerAsync()
    {
        if (_runtime.Audio.Blocker is not null)
        {
            await _runtime.Platform.RequestPermissionsAsync();
            await _runtime.Registry.RefreshAsync();
        }
        else
        {
            _runtime.Platform.OpenBluetoothSettings();
        }

        RefreshBanner();
    }

    [RelayCommand]
    private Task RefreshAsync() => _runtime.Registry.RefreshAsync();

    /// <summary>The empty list's way out: earbuds are paired in the phone's Bluetooth settings, not in Samaat.</summary>
    [RelayCommand]
    private Task OpenBluetoothSettingsAsync()
    {
        _runtime.Platform.OpenBluetoothSettings();
        return Task.CompletedTask;
    }

    public void ShowMessage(string text)
    {
        Message = text;
        _messageTimer?.Dispose();
        _messageTimer = _runtime.Time.CreateTimer(_ => _post(() =>
        {
            if (Message == text)
            {
                Message = null;
            }
        }), null, MessageLifetime, Timeout.InfiniteTimeSpan);
    }

    [RelayCommand]
    private void DismissMessage() => Message = null;

    private void RefreshBanner()
    {
        if (_runtime.Audio.Blocker is { } blocker)
        {
            BannerText = blocker;
            BannerAction = "Allow";
        }
        else if (!_runtime.Audio.IsBluetoothOn)
        {
            BannerText = "Bluetooth is off";
            BannerAction = _runtime.Platform.Words.TurnOnBluetooth;
        }
        else
        {
            BannerText = null;
        }
    }

    private void SyncDevices()
    {
        var current = _runtime.Registry.Devices;
        foreach (var stale in Devices.Where(vm => !current.Contains(vm.Device)).ToList())
        {
            // The same earbuds, opened again (their driver answered, or they came back): keep their row and the open page.
            if (current.FirstOrDefault(d => d.Identity.Id == stale.Device.Identity.Id) is { } again && Devices.All(vm => vm.Device != again))
            {
                var fresh = NewItem(again);
                var open = ReferenceEquals(SelectedDevice, stale);
                Devices[Devices.IndexOf(stale)] = fresh;
                if (open)
                {
                    SelectedDevice = fresh;
                }

                stale.Dispose();
                continue;
            }

            if (ReferenceEquals(SelectedDevice, stale))
            {
                SelectedDevice = null;
            }

            stale.Dispose();
            Devices.Remove(stale);
        }

        foreach (var device in current.Where(d => Devices.All(vm => vm.Device != d)))
        {
            Devices.Add(NewItem(device));
        }

        OnPropertyChanged(nameof(HasDevices));
        OnPropertyChanged(nameof(ShowDeviceList));
        OnPropertyChanged(nameof(ShowEmpty));
        OnPropertyChanged(nameof(ShowLooking));
        OnPropertyChanged(nameof(ShowBlocked));
        OnPropertyChanged(nameof(ShowBanner));
    }

    private DeviceItemViewModel NewItem(IEarbudDevice device) =>
        new(device, _runtime, _post, ShowMessage, () => GoAcross(MobileTab.Computer), () => OpenDiagnostics(device));

    public void Dispose()
    {
        _messageTimer?.Dispose();
        CloseDiagnostics();
        Computer.Dispose();
        foreach (var device in Devices)
        {
            device.Dispose();
        }
    }
}
