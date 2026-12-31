using Avalonia.Media.Imaging;
using Samaat.Core.Battery;
using Samaat.UI.Controls;
using Samaat.UI.Solids;

namespace Samaat.Mobile.ViewModels;

/// <summary>
/// One battery figure with the desktop's anatomy: label, value and unit apart, a level bar, and a meta line.
/// Low and critical follow the alert policy (the settings' thresholds) and always say so in words.
/// </summary>
public sealed class BatteryCellViewModel
{
    /// <param name="isLive">Whether the device is connected here now; an old reading can't say a bud is in use.</param>
    public BatteryCellViewModel(BatteryReading reading, BatteryAlertPolicy policy, bool isLive)
    {
        Component = reading.Component;
        Label = reading.Component switch
        {
            BatteryComponent.Left => "Left bud",
            BatteryComponent.Right => "Right bud",
            BatteryComponent.Case => "Case",
            _ => "Battery",
        };
        HasLevel = reading.Percent is not null;
        Percent = reading.Percent ?? 0;
        Value = reading.Percent?.ToString() ?? "–";
        Unit = HasLevel ? "%" : "";
        IsCharging = reading.IsCharging;
        IsCritical = HasLevel && Percent <= policy.CriticalThreshold && !IsCharging;
        IsLow = HasLevel && Percent <= policy.LowThreshold && !IsCharging && !IsCritical;
        var state = IsCritical ? "Critical" : IsLow ? "Low" : IsCharging ? "Charging" : reading.Charging == ChargingState.Full ? "Full" : "";
        var where = reading.Status switch
        {
            BudStatus.InCase => "In case",
            BudStatus.Connected when isLive => "In use",
            BudStatus.Disconnected => "Not connected",
            _ => "",
        };
        Meta = string.Join(" · ", new[] { state, where }.Where(t => t.Length > 0));
        AccessibleText = HasLevel
            ? $"{Label}, {Value} percent{(state.Length > 0 ? $", {state.ToLowerInvariant()}" : "")}"
            : $"{Label}, no reading";
    }

    public BatteryComponent Component { get; }

    public string Label { get; }

    public string Value { get; }

    public string Unit { get; }

    public double Percent { get; }

    public bool HasLevel { get; }

    public bool IsLow { get; }

    public bool IsCritical { get; }

    public bool IsCharging { get; }

    public string Meta { get; }

    public string AccessibleText { get; }
}

/// <summary>One piece of the device in the hero (left bud, right bud, case) with its level, inside its own battery ring.</summary>
public sealed class PieceFigureViewModel
{
    /// <param name="cell">The battery figure for this piece, or null when the device doesn't report it.</param>
    /// <param name="photo">The model's own photo of the piece; without one Samaat draws it.</param>
    /// <param name="solid">How the model makes this piece, for turning it; null while the picture is all there is.</param>
    public PieceFigureViewModel(BatteryComponent component, BatteryCellViewModel? cell, Bitmap? photo = null, SolidPiece? solid = null)
    {
        Piece = component switch
        {
            BatteryComponent.Left => BudPiece.LeftBud,
            BatteryComponent.Right => BudPiece.RightBud,
            _ => BudPiece.Case,
        };
        Label = component switch
        {
            BatteryComponent.Left => "Left bud",
            BatteryComponent.Right => "Right bud",
            _ => "Case",
        };
        Photo = photo;
        Solid = solid;
        HasLevel = cell?.HasLevel == true;
        Percent = cell?.Percent ?? 0;
        Value = cell?.Value ?? "–";
        Unit = cell?.Unit ?? "";
        IsCharging = cell?.IsCharging == true;
        IsLow = cell?.IsLow == true;
        IsCritical = cell?.IsCritical == true;
        Meta = cell is null ? "Not reported" : cell.Meta;
        AccessibleText = cell is null ? $"{Label}, not reported" : cell.AccessibleText;
    }

    public BudPiece Piece { get; }

    public Bitmap? Photo { get; }

    public SolidPiece? Solid { get; }

    public bool IsDrawn => Photo is null;

    public string Label { get; }

    public double Percent { get; }

    public string Value { get; }

    public string Unit { get; }

    public bool HasLevel { get; }

    public bool IsCharging { get; }

    public bool IsLow { get; }

    public bool IsCritical { get; }

    /// <summary>"Low · In use", "Charging · In case", "Not reported".</summary>
    public string Meta { get; }

    public string AccessibleText { get; }
}
