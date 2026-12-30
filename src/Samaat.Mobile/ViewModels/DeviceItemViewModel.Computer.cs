using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Samaat.Handoff;
using Samaat.Handoff.Bluetooth;
using Samaat.Handoff.Moving;
using Samaat.Handoff.Protocol;

namespace Samaat.Mobile.ViewModels;

// Moving to and from the computer: works with any earbuds (decided by ComputerMoveState).
public sealed partial class DeviceItemViewModel
{
    private readonly HandoffTrack _track = new();

    /// <summary>The picture of where the earbuds are shows once the computer is there to be one end of it.</summary>
    [ObservableProperty]
    public partial bool ShowTrack { get; set; }

    /// <summary>0 is the computer, 1 this phone.</summary>
    [ObservableProperty]
    public partial double TrackPosition { get; set; }

    [ObservableProperty]
    public partial string TrackText { get; set; } = "";

    [ObservableProperty]
    public partial string ComputerTitle { get; set; } = "Your computer";

    [ObservableProperty]
    public partial string ComputerStateText { get; set; } = "";

    /// <summary>What the open link to the computer runs over; shown while there is one.</summary>
    [ObservableProperty]
    public partial string? ComputerLinkText { get; set; }

    [ObservableProperty]
    public partial bool IsComputerOnline { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ComputerRow), nameof(NoiseRow))]
    public partial bool ShowPairComputer { get; set; }

    /// <summary>Above noise control when they can be moved, below it while it only offers to pair.</summary>
    public int ComputerRow => ShowPairComputer ? 1 : 0;

    public int NoiseRow => 1 - ComputerRow;

    [ObservableProperty]
    public partial bool CanSendToComputer { get; set; }

    [ObservableProperty]
    public partial bool CanBringHere { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowConnect), nameof(CanToggleLink))]
    public partial bool ComputerHasThem { get; set; }

    [ObservableProperty]
    public partial string SendText { get; set; } = "Move to computer";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowProgress))]
    public partial string? ProgressText { get; set; }

    public bool ShowProgress => ProgressText is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSuccess), nameof(ShowFailure))]
    public partial string? ResultText { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSuccess), nameof(ShowFailure))]
    public partial bool ResultIsError { get; set; }

    public bool ShowSuccess => ResultText is not null && !ResultIsError;

    public bool ShowFailure => ResultText is not null && ResultIsError;

    [ObservableProperty]
    public partial bool IsMoving { get; set; }

    public Task PendingMove { get; private set; } = Task.CompletedTask;

    [RelayCommand]
    private void PairComputer() => _openComputer();

    [RelayCommand]
    private Task SendToComputerAsync() => PendingMove = MoveAsync(HandoffDirection.ToComputer);

    [RelayCommand]
    private Task BringHereAsync() => PendingMove = MoveAsync(HandoffDirection.ToPhone);

    private void ApplyComputerState()
    {
        var link = _runtime.Computer;
        var state = ComputerMoveState.From(link.Computer?.Name, link.State == ComputerLinkState.Online, link.ComputerDevices, Address,
            IsConnected, IsMoving, link.IsBluetoothReady, link.BluetoothBlocker);
        ComputerLinkText = link.Link switch
        {
            LinkKind.WiFi => "Linked over Wi-Fi",
            LinkKind.Bluetooth => "Linked over Bluetooth",
            _ => null,
        };
        ComputerTitle = state.Title;
        SendText = state.SendText;
        IsComputerOnline = state.IsOnline;
        ShowPairComputer = state.ShowPair;
        ComputerStateText = state.StateText;
        ComputerHasThem = state.ComputerHasThem;
        CanSendToComputer = state.CanSend;
        CanBringHere = state.CanBringHere;

        _track.Rest(state.ComputerHasThem, IsConnected);
        TrackPosition = _track.Position;
        TrackText = (state.ComputerHasThem, IsConnected) switch
        {
            (true, true) => $"The earbuds are on {state.Title} and this phone",
            (true, false) => $"The earbuds are on {state.Title}",
            (false, true) => "The earbuds are on this phone",
            _ => $"The earbuds are on neither {state.Title} nor this phone",
        };
        ShowTrack = state.IsOnline && link.ComputerDevices.Any(d => d.Address == Address);
    }

    private void Follow(HandoffDirection direction, HandoffProgress progress)
    {
        _track.Follow(direction, progress);
        TrackPosition = _track.Position;
    }

    private async Task MoveAsync(HandoffDirection direction)
    {
        if (Address is null || IsMoving)
        {
            return;
        }

        IsMoving = true;
        ResultText = null;
        if (_runtime.Computer.IsBluetoothReady)
        {
            ProgressText = $"Connecting to {ComputerTitle} over Bluetooth…";
        }

        Refresh();
        var result = await _runtime.Computer.RequestMoveAsync(Address, direction);
        IsMoving = false;
        ProgressText = null;
        Follow(direction, new HandoffProgress(HandoffStage.Done, result.Message, result.Outcome));
        ResultIsError = !result.Succeeded;
        ResultText = result.Message;
        if (!result.Succeeded)
        {
            _onMessage(result.Message);
        }

        Refresh();
    }

    private void OnProgress(object? sender, HandoffProgressMessage progress)
    {
        if (MessageCodec.NormalizeAddress(progress.Address) != Address)
        {
            return;
        }

        _post(() =>
        {
            if (progress.Stage == HandoffStage.Done)
            {
                ProgressText = null;
                if (!IsMoving)
                {
                    // A move started on the computer: it can fail there too, and the phone must not call that a success.
                    ResultIsError = progress.Failed;
                    ResultText = progress.Text;
                }
            }
            else
            {
                if (!IsMoving)
                {
                    ResultText = null;
                }

                ProgressText = progress.Text;
            }

            Follow(progress.Direction, new HandoffProgress(progress.Stage, progress.Text, progress.Outcome));
            ApplyComputerState();
        });
    }
}
