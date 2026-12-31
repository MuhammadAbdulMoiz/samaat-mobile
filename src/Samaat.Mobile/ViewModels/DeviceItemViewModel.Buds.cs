using CommunityToolkit.Mvvm.ComponentModel;
using Samaat.Core.Battery;
using Samaat.UI.Solids;

namespace Samaat.Mobile.ViewModels;

// Where each bud stands: on its ring, or in the case. The rules are the desktop's (external/samaat.io/src/Samaat.App,
// DeviceViewModel.Place); only what the earbuds themselves report counts.
public sealed partial class DeviceItemViewModel
{
    private BudPlacement? _leftPlace, _rightPlace;

    public StagedBudViewModel LeftBud { get; } = new("Left");

    public StagedBudViewModel RightBud { get; } = new("Right");

    /// <summary>
    /// Earbuds that aren't connected to this phone are both in the case. A connected pair with neither bud connected is a
    /// reading that makes no sense: then nothing changes.
    /// </summary>
    private void PlaceBuds()
    {
        var (left, right) = (_battery?.Current.Get(BatteryComponent.Left), _battery?.Current.Get(BatteryComponent.Right));
        var nonsense = IsConnected && left?.Status == BudStatus.Disconnected && right?.Status == BudStatus.Disconnected;
        Place(LeftBud, ref _leftPlace, left);
        Place(RightBud, ref _rightPlace, right);

        void Place(StagedBudViewModel bud, ref BudPlacement? place, BatteryReading? reading)
        {
            place ??= new BudPlacement(bud, _runtime.Time, ApplyPieces);
            var away = BatteryState.IsPutAway(reading);
            if (!nonsense)
            {
                place.Report(away || !IsConnected);
            }

            bud.Place = !IsConnected || !away || nonsense ? "" : reading?.Status == BudStatus.Disconnected ? "not connected" : "in the case";
        }
    }

    /// <summary>The buds that aren't on their rings, for the case on the stage.</summary>
    private HeldBuds BudsInCase => (_leftPlace?.IsInCase == true ? HeldBuds.Left : 0) | (_rightPlace?.IsInCase == true ? HeldBuds.Right : 0);

    /// <summary>What a screen reader says at a bud's level: the level, and where the bud is.</summary>
    public string LeftBudName => LeftBud.Describe(LeftPiece);

    public string RightBudName => RightBud.Describe(RightPiece);
}

/// <summary>One bud on the stage. It stays the same object while its levels come and go, so a movement isn't cut short by a new reading.</summary>
public sealed partial class StagedBudViewModel(string side) : ObservableObject, IStagedBud
{
    /// <summary>The earbuds say that this bud isn't in use: it's in the case, or not connected.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStored), nameof(Caption))]
    public partial bool IsPutAway { get; set; }

    [ObservableProperty]
    public partial bool IsLeaving { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Caption))]
    public partial bool IsEntering { get; set; }

    /// <summary>The model is there in 3D. Only that can show a bud in the case; the picture's case is empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStored))]
    public partial bool HasModel { get; set; }

    /// <summary>It stands in the case, so its ring is empty.</summary>
    public bool IsStored => IsPutAway && HasModel;

    /// <summary>Where it is when it isn't in use, in a few words; empty while it is, or when nobody knows.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Caption))]
    public partial string Place { get; set; } = "";

    /// <summary>The words change with the picture, not before it.</summary>
    private bool SaysPlace => Place.Length > 0 && (IsPutAway || IsEntering);

    /// <summary>What stands under its level. A phone has no room for "Right bud · not connected".</summary>
    public string Caption => SaysPlace ? $"{side} · {Place}" : $"{side} bud";

    public string Describe(PieceFigureViewModel? piece) => SaysPlace ? $"{piece?.AccessibleText}, {Place}" : piece?.AccessibleText ?? "";
}
