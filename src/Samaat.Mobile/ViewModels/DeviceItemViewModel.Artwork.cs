using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Samaat.Core.Battery;
using Samaat.Core.Devices;
using Samaat.Core.Profiles;
using Samaat.Mobile.Diagnostics;

namespace Samaat.Mobile.ViewModels;

// Artwork: the desktop's looks, from the same devices/ photos and ArtworkLook.Resolve.
public sealed partial class DeviceItemViewModel
{
    /// <summary>Whether this device draws two buds (true) or a headset (false) in the "?" look.</summary>
    public bool HasBuds => IsEarbuds(Device);

    /// <summary>It reports a left bud, or its name says so.</summary>
    internal static bool IsEarbuds(IEarbudDevice device) =>
        device.GetFeature<IBatteryFeature>()?.Components.Contains(BatteryComponent.Left) == true || DeviceNames.LooksLikeEarbuds(device.Identity.Name);

    public string ArtworkLabel => $"{Name} {(HasBuds ? "earbuds" : "headset")}";

    /// <summary>The model photo inside the ring; null for the "?" looks.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasArtworkImage), nameof(ShowDrawnBuds), nameof(ShowDrawnHeadset))]
    public partial Bitmap? ArtworkImage { get; set; }

    public bool HasArtworkImage => ArtworkImage is not null;

    /// <summary>The light this device stands in, from its own picture.</summary>
    [ObservableProperty]
    public partial Avalonia.Media.Color Tone { get; set; } = UI.Controls.StageTone.Neutral;

    /// <summary>The list row's picture when there's no photo: a drawn pair of buds, or headphones.</summary>
    public bool ShowDrawnBuds => !HasArtworkImage && HasBuds;

    public bool ShowDrawnHeadset => !HasArtworkImage && !HasBuds;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRing), nameof(ShowPieces))]
    public partial bool ShowArtworkParts { get; set; }

    [ObservableProperty]
    public partial bool ShowUnknownSingle { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRing), nameof(ShowPieces))]
    public partial bool ShowUnknownPieces { get; set; }

    /// <summary>The ring (with a photo or the single "?" drawing) shows unless the look is in separate pieces.</summary>
    public bool ShowRing => !ShowPieces;

    /// <summary>Each piece in its own ring: the model's photos of its parts, or Samaat's drawings.</summary>
    public bool ShowPieces => ShowArtworkParts || ShowUnknownPieces;

    /// <summary>Left bud, right bud and case with their levels, in photos or drawn; "–" when not reported.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LeftPiece), nameof(RightPiece), nameof(CasePiece))]
    public partial IReadOnlyList<PieceFigureViewModel> Pieces { get; set; } = [];

    public PieceFigureViewModel? LeftPiece => Pieces.Count > 0 ? Pieces[0] : null;

    public PieceFigureViewModel? RightPiece => Pieces.Count > 1 ? Pieces[1] : null;

    public PieceFigureViewModel? CasePiece => Pieces.Count > 2 ? Pieces[2] : null;

    /// <summary>"Change look": Automatic, the two "?" looks, then every model with a photo.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<LookOptionViewModel> LookOptions { get; set; } = [];

    private void ChangeLook(string key)
    {
        _lookChoice = key == ArtworkLook.Automatic ? null : key;
        _runtime.Looks.Set(Device.Identity.Id, _lookChoice);
        ApplyLook();
    }

    private bool ReportsBuds => _battery?.Current is { } state
        && (state.Get(BatteryComponent.Left) is not null || state.Get(BatteryComponent.Right) is not null);

    private void ApplyLook()
    {
        var profiles = _runtime.Profiles.Profiles;
        var look = ArtworkLook.Resolve(_lookChoice, _profile, profiles, ReportsBuds);
        List<Bitmap> retired = [];
        if (!Equals(look, _look))
        {
            _look = look;
            var oldImage = ArtworkImage;
            var oldParts = _partBitmaps;
            ArtworkImage = Load(look.Profile?.Image);
            Tone = UI.Controls.StageTone.Of(ArtworkImage);
            if (look.Profile is not null && ArtworkImage is null)
            {
                look = _look = new ResolvedLook(ReportsBuds ? LookKind.UnknownPieces : LookKind.UnknownSingle); // no photo to show
            }

            _partBitmaps = [];
            if (look.Kind == LookKind.PartsPhoto && look.Profile!.PartImages is { } parts)
            {
                var bitmaps = new[] { parts.Left, parts.Right, parts.Case }.Select(Load).ToList();
                if (bitmaps.All(b => b is not null))
                {
                    _partBitmaps = bitmaps!;
                }
                else
                {
                    bitmaps.ForEach(b => b?.Dispose());
                    look = _look = new ResolvedLook(LookKind.Photo, look.Profile); // a broken part photo keeps the whole photo
                }
            }

            ShowArtworkParts = look.Kind == LookKind.PartsPhoto;
            ShowUnknownSingle = look.Kind == LookKind.UnknownSingle;
            ShowUnknownPieces = look.Kind == LookKind.UnknownPieces;
            oldImage?.Dispose();
            retired = [.. oldParts];
        }

        BatteryComponent[] pieces = [BatteryComponent.Left, BatteryComponent.Right, BatteryComponent.Case];
        Pieces = [.. pieces.Select((component, i) =>
            new PieceFigureViewModel(component, Battery.FirstOrDefault(c => c.Component == component), _partBitmaps.Count == 3 ? _partBitmaps[i] : null))];
        if (retired.Count > 0)
        {
            retired.ForEach(b => b.Dispose()); // after the pieces moved on to the new photos
        }

        var key = ArtworkLook.MenuKey(_lookChoice, profiles);
        if (LookOptions.Count == 0 || LookOptions.Single(o => o.IsSelected).Key != key)
        {
            LookOptionViewModel Option(string k, string label) => new(k, label, k == key, new RelayCommand(() => ChangeLook(k)));
            LookOptions =
            [
                Option(ArtworkLook.Automatic, "Automatic"),
                Option(ArtworkLook.UnknownSingle, "Unknown · single"),
                Option(ArtworkLook.UnknownPieces, "Unknown · separate pieces"),
                .. profiles.Where(p => p.Image is not null).OrderBy(p => p.DisplayName, StringComparer.CurrentCultureIgnoreCase)
                    .Select(p => Option(p.Id, p.DisplayName)),
            ];
        }
    }

    private static Bitmap? Load(string? path)
    {
        try
        {
            return path is null ? null : new Bitmap(path);
        }
        catch (Exception ex)
        {
            MobileLog.Error($"Loading the artwork photo {path}", ex);
            return null; // a broken image file falls back to the drawn artwork
        }
    }
}

/// <summary>One entry of the "Change look" menu; <see cref="Key"/> is "auto", "unknown.single", "unknown.pieces" or a profile id.</summary>
public sealed record LookOptionViewModel(string Key, string Label, bool IsSelected, System.Windows.Input.ICommand Select)
{
    public string AccessibleName => IsSelected ? $"{Label}, current look" : Label;
}

