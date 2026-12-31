using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Samaat.Core.Commands;

namespace Samaat.Mobile.ViewModels;

// The link to this phone: "Connected" on the page opens a sheet with Disconnect in it, so ending the link takes a look first
// and is never one slip away. Once they're away, the page itself has Connect.
public sealed partial class DeviceItemViewModel
{
    private static readonly TimeSpan PhoneLinkTimeout = TimeSpan.FromSeconds(60);

    private CancellationTokenSource? _linkWait;
    private bool _lettingGo; // Disconnect was pressed and is under way
    private bool _letGo; // it was Disconnect that ended this link, not the case or the range

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowConnect), nameof(ShowDisconnect), nameof(CanToggleLink), nameof(ToggleLinkText), nameof(AccessibleText), nameof(CanControlNoise), nameof(CanControlEq), nameof(CanControlHosts), nameof(OutsideSound),
        nameof(ShowLinkNote), nameof(LinkNoteText), nameof(LinkChipText), nameof(LinkChipName))]
    [NotifyCanExecuteChangedFor(nameof(RefreshBatteryCommand), nameof(OpenLinkSheetCommand))]
    public partial bool IsConnected { get; set; }

    [ObservableProperty]
    public partial string ConnectionText { get; set; } = "";

    /// <summary>The same on the list, where the room goes to the name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LinkChipText), nameof(LinkChipName), nameof(LinkNoteText))]
    public partial string ShortConnectionText { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowConnect), nameof(ShowDisconnect), nameof(CanToggleLink), nameof(LinkChipText), nameof(LinkChipName), nameof(LinkNoteText), nameof(ShowLinkNote), nameof(LinkSheetText), nameof(DisconnectText))]
    public partial bool IsLinkBusy { get; set; }

    /// <summary>Hidden while the computer has the earbuds: then "Bring to this phone" is the one primary action.</summary>
    public bool ShowConnect => Address is not null && !IsConnected && !IsLinkBusy && !ComputerHasThem;

    public bool ShowDisconnect => Address is not null && IsConnected && !IsLinkBusy;

    /// <summary>What a swipe on the list does: the same as on the page, whichever of the two it is.</summary>
    public bool CanToggleLink => ShowConnect || ShowDisconnect;

    public string ToggleLinkText => IsConnected ? "Disconnect" : "Connect";

    [RelayCommand]
    private Task ToggleLinkAsync() => CanToggleLink ? RunLinkAsync(!IsConnected) : Task.CompletedTask;

    [RelayCommand]
    private Task ConnectAsync() => RunLinkAsync(true);

    [RelayCommand]
    private Task DisconnectAsync() => RunLinkAsync(false);

    // The sheet

    /// <summary>The sheet over the page, about this phone's link to the earbuds.</summary>
    [ObservableProperty]
    public partial bool IsLinkSheetOpen { get; private set; }

    [RelayCommand(CanExecute = nameof(IsConnected))]
    private void OpenLinkSheet()
    {
        // What the phone allows can have become known since the page was built.
        OnPropertyChanged(nameof(LinkSheetText));
        OnPropertyChanged(nameof(HasDisconnect));
        OnPropertyChanged(nameof(DisconnectText));
        IsLinkSheetOpen = true;
    }

    /// <summary>Closes it; a wait for the person's own tap in the phone's settings ends with it.</summary>
    [RelayCommand]
    public void CloseLinkSheet()
    {
        IsLinkSheetOpen = false;
        _linkWait?.Cancel();
    }

    /// <summary>The state in one word or two, also while it is changing.</summary>
    public string LinkChipText => !IsLinkBusy ? ShortConnectionText : IsConnected ? "Disconnecting…" : "Connecting…";

    public string LinkChipName => $"{LinkChipText}. Open to disconnect";

    /// <summary>In the sheet, before the button: what it means, or that the phone leaves it to the person and where.</summary>
    public string LinkSheetText => IsLinkBusy && !_runtime.Platform.CanDisconnect ? "Waiting for you to disconnect them there. This closes by itself once they're gone."
        : _runtime.Platform.CanDisconnect ? "Sound and controls stop here. They stay paired, so you can connect again any time."
        : _runtime.Platform.Words.DisconnectYourself;

    /// <summary>No button where all the phone lets an app do is say where to tap.</summary>
    public bool HasDisconnect => Address is not null && (_runtime.Platform.CanDisconnect || _runtime.Platform.Words.DisconnectThere is not null);

    public string DisconnectText => _runtime.Platform.CanDisconnect
        ? IsLinkBusy ? "Disconnecting…" : "Disconnect"
        : IsLinkBusy ? "Waiting…" : _runtime.Platform.Words.DisconnectThere ?? "";

    // The strip on the stage once they're away, or when it didn't work

    /// <summary>Why the last Connect or Disconnect didn't work; null once the state changes or the next try starts.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLinkError), nameof(ShowLinkNote), nameof(LinkNoteText), nameof(CardErrorText), nameof(HasCardError))]
    public partial string? LinkError { get; private set; }

    public bool HasLinkError => LinkError is not null;

    /// <summary>Under the earbuds: not connected and the way to change it, or a try that failed.</summary>
    public bool ShowLinkNote => !IsConnected || HasLinkError;

    public string LinkNoteText => LinkError ?? (IsLinkBusy ? "Connecting…" : _letGo ? "Disconnected" : ShortConnectionText);

    private async Task RunLinkAsync(bool connect)
    {
        if (Address is null || IsLinkBusy)
        {
            return;
        }

        var wasConnected = IsConnected;
        using var wait = _linkWait = new CancellationTokenSource();
        IsLinkBusy = true;
        ErrorText = null;
        LinkError = null;
        _lettingGo = !connect;
        string? failure = null;
        try
        {
            var result = await CommandRunner.RunAsync(Device.Identity.Id, connect ? "Connecting this phone" : "Disconnecting this phone",
                ct => connect ? _runtime.Audio.ConnectAsync(Address, PhoneLinkTimeout, ct) : _runtime.Audio.DisconnectAsync(Address, PhoneLinkTimeout, ct),
                PhoneLinkTimeout + TimeSpan.FromSeconds(2), _runtime.Time, wait.Token);
            failure = result.Succeeded ? null : result.UserMessage;
        }
        catch (OperationCanceledException) when (wait.IsCancellationRequested)
        {
            // The person closed the sheet: they changed their mind, which is no failure.
        }
        finally
        {
            _linkWait = null;
            IsLinkBusy = false;
            Refresh();
            _lettingGo = false;
        }

        if (failure is not null && IsConnected == wasConnected)
        {
            LinkError = failure;
            IsLinkSheetOpen = false; // the page says what went wrong
        }
    }

    /// <summary>The link came up or went: what was said about the one before no longer holds.</summary>
    private void OnLinkChanged(bool connected)
    {
        _letGo = !connected && (_lettingGo || HasLinkError); // a Disconnect that seemed to fail can still arrive late
        LinkError = null;
        IsLinkSheetOpen = false;
        OnPropertyChanged(nameof(LinkNoteText));
    }
}
