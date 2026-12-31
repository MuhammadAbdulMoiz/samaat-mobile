using System.Collections.ObjectModel;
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

    /// <summary>
    /// The "Change look" menu (<see cref="ArtworkLook.Menu"/>), one level at a time: a group takes the list's place with a way
    /// back on top, since a menu beside a menu doesn't fit a phone.
    /// </summary>
    public ObservableCollection<LookOptionViewModel> LookOptions { get; } = [];

    private IReadOnlyList<LookEntry> _lookMenu = [];
    private (string Key, bool HasOwn)? _lookMenuFor;

    /// <summary>
    /// Set by the view. A tapped line has to stay in the menu until the menu has closed around it, so a new look's list waits
    /// for that; and the menu starts at its first list the next time.
    /// </summary>
    public bool IsLookMenuOpen
    {
        get;
        set
        {
            field = value;
            if (!value)
            {
                ShowLooks([]);
            }
        }
    }

    private void ShowLooks(IReadOnlyList<LookEntry> path)
    {
        IReadOnlyList<LookEntry> level = path.Count == 0 ? _lookMenu : path[^1].Entries!;
        LookOptions.Clear(); // the same list, filled anew: an open menu doesn't take another one
        if (path.Count > 0)
        {
            LookOptions.Add(new LookOptionViewModel(new LookEntry(null, path[^1].Label, false), () => ShowLooks([.. path.SkipLast(1)])) { IsBack = true });
        }

        foreach (var entry in level)
        {
            LookOptions.Add(new LookOptionViewModel(entry, entry.Entries is null ? () => ChangeLook(entry.Key!) : () => ShowLooks([.. path, entry])));
        }
    }

    private string? OwnPicture => _runtime.Pictures?.Find(Device.Identity.Id);

    /// <summary>Takes in a picture the person picks: a small copy is kept on this phone, the file itself isn't touched.</summary>
    public async Task ChooseOwnPictureAsync()
    {
        if (_runtime is not { Pictures: { } pictures, PickPicture: { } pick })
        {
            return;
        }

        try
        {
            await using var file = await pick();
            if (file is null)
            {
                return;
            }

            var (picture, problem) = await Task.Run(() => (UI.OwnPicture.Read(file, out var p), p));
            if (picture is null)
            {
                _onMessage(problem!);
                return;
            }

            pictures.Save(Device.Identity.Id, picture);
        }
        catch (Exception ex) // the phone's picker and file providers fail in their own ways
        {
            MobileLog.Error("Taking in the chosen picture", ex);
            _onMessage("Samaat couldn't open or keep that picture. Try another file.");
            return;
        }

        _look = null; // the file has the same name as the one before it
        ChangeLook(ArtworkLook.Own);
    }

    private void ChangeLook(string key)
    {
        switch (key)
        {
            case ArtworkLook.ChooseOwn:
                ChooseOwnPictureAsync().Observe("Choosing a picture");
                return;
            case ArtworkLook.RemoveOwn:
                try
                {
                    _runtime.Pictures?.Remove(Device.Identity.Id);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    MobileLog.Error("Removing the chosen picture", ex);
                    _onMessage("Samaat couldn't remove that picture. Try again.");
                    return;
                }

                key = _lookChoice is null or ArtworkLook.Own ? ArtworkLook.Automatic : _lookChoice;
                break;
        }

        _lookChoice = key == ArtworkLook.Automatic ? null : key;
        _runtime.Looks.Set(Device.Identity.Id, _lookChoice);
        ApplyLook();
    }

    /// <summary>True for a moment after the earbuds connect: the pieces come out of their case (Styles/Hero.axaml).</summary>
    [ObservableProperty]
    public partial bool HasJustConnected { get; set; }

    private static readonly TimeSpan JustConnectedFor = TimeSpan.FromSeconds(1.5);
    private readonly bool _seenBefore;
    private ITimer? _justConnected;

    partial void OnIsConnectedChanged(bool value)
    {
        _justConnected?.Dispose();
        _justConnected = null;
        HasJustConnected = value && _seenBefore; // connected when Samaat started is not news
        if (HasJustConnected)
        {
            _justConnected = _runtime.Time.CreateTimer(_ => _post(() => HasJustConnected = false), null, JustConnectedFor, Timeout.InfiniteTimeSpan);
        }
    }

    private bool ReportsBuds => _battery?.Current is { } state
        && (state.Get(BatteryComponent.Left) is not null || state.Get(BatteryComponent.Right) is not null);

    private void ApplyLook()
    {
        var profiles = _runtime.Profiles.Profiles;
        var own = OwnPicture;
        var look = ArtworkLook.Resolve(_lookChoice, _profile, profiles, ReportsBuds, own);
        List<Bitmap> retired = [];
        if (!Equals(look, _look))
        {
            _look = look;
            var oldImage = ArtworkImage;
            var oldParts = _partBitmaps;
            ArtworkImage = Load(look.Image);
            Tone = UI.Controls.StageTone.Of(ArtworkImage);
            if (look.Image is not null && ArtworkImage is null)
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

        var menu = (ArtworkLook.MenuKey(_lookChoice, profiles, own is not null), own is not null);
        if (_lookMenuFor != menu)
        {
            _lookMenuFor = menu;
            _lookMenu = ArtworkLook.Menu(_lookChoice, _profile, profiles, own is not null);
            if (!IsLookMenuOpen)
            {
                ShowLooks([]);
            }
        }
    }

    private Bitmap? Load(string? path)
    {
        try
        {
            if (path is null)
            {
                return null;
            }

            using var file = _runtime.OpenPicture(path);
            return new Bitmap(file);
        }
        catch (Exception ex)
        {
            MobileLog.Error($"Loading the artwork photo {path}", ex);
            return null; // a broken image file falls back to the drawn artwork
        }
    }
}

/// <summary>One line of the "Change look" menu and what a tap does; a group and the way back keep the menu open.</summary>
public sealed class LookOptionViewModel(LookEntry entry, Action pick)
{
    public string Label => entry.Label;

    public bool IsSelected => entry.IsSelected;

    public System.Windows.Input.ICommand Select { get; } = new RelayCommand(pick);

    public bool IsBack { get; init; }

    public bool IsGroup => entry.Entries is not null;

    public bool KeepsOpen => IsBack || IsGroup;

    /// <summary>The dot before a colour's name; null for everything else.</summary>
    public Avalonia.Media.IBrush? Swatch { get; } =
        Avalonia.Media.Color.TryParse(entry.Swatch, out var colour) ? new Avalonia.Media.Immutable.ImmutableSolidColorBrush(colour) : null;

    public bool HasSwatch => Swatch is not null;

    /// <summary>The tick of an entry without a dot; a colour's dot gets a ring instead.</summary>
    public bool ShowsTick => IsSelected && !HasSwatch;

    public bool ShowsRing => IsSelected && HasSwatch;

    public string AccessibleName => IsBack ? $"Back from {Label}" : !IsSelected ? Label : IsGroup ? $"{Label}, holds the current look" : $"{Label}, current look";
}
