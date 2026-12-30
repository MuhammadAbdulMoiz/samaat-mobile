using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Samaat.Core.Capabilities;
using Samaat.Core.Commands;
using Samaat.Core.NoiseControl;

namespace Samaat.Mobile.ViewModels;

// Sound: noise control modes and the EQ presets stored on the earbuds. The levels and extras are in DeviceItemViewModel.NoiseLevels.cs.
public sealed partial class DeviceItemViewModel
{
    // Noise control

    private int _noiseCommands;

    public bool HasNoise => _noise is not null && _noise.Options.Modes.Count > 0;

    public NoiseControlLayout NoiseLayout => NoiseControlPresentation.LayoutFor(_noise?.Options);

    public bool IsNoiseUnavailable => NoiseLayout == NoiseControlLayout.None;

    public bool IsNoiseToggle => NoiseLayout == NoiseControlLayout.Toggle;

    public bool IsNoiseSelector => NoiseLayout == NoiseControlLayout.Selector;

    public string NoiseUnavailableText => _noise is null
        ? "Samaat can't control noise cancelling on this device yet. That needs support for this model's own protocol."
        : "This model doesn't have noise control.";

    /// <summary>Connected, and the device lets Samaat change its noise control (not read-only).</summary>
    public bool CanControlNoise => IsConnected && _noise is not null && _noise.Access != CapabilityAccess.ReadOnly;

    public ObservableCollection<OptionViewModel> NoiseModes { get; } = [];

    /// <summary>On the list, several devices have the same four keys: this says whose they are.</summary>
    public string NoiseGroupName => $"Noise control for {Name}";

    // EQ

    public bool HasEq => _eq is not null && _eq.Presets.Count > 0;

    public bool CanControlEq => IsConnected && HasEq;

    public ObservableCollection<OptionViewModel> EqPresets { get; } = [];

    private void RefreshNoise()
    {
        if (_noise is null)
        {
            return;
        }

        OptionViewModel.Update(NoiseModes, [.. NoiseControlPresentation.OrderedModes(_noise.Options)
            .Select(mode => new OptionViewModel(
                NoiseControlPresentation.Label(mode),
                NoiseControlPresentation.Description(mode),
                _noise.Current.Mode == mode,
                () => SetNoiseAsync(ct => _noise.SetModeAsync(mode, ct)),
                mode switch
                {
                    NoiseMode.NoiseCancelling => "Icon.NoiseCancelling",
                    NoiseMode.Adaptive => "Icon.Adaptive",
                    NoiseMode.Transparency => "Icon.Transparency",
                    _ => "Icon.CircleOff",
                }) { Glyph = GlyphFor(mode), ShortLabel = NoiseControlPresentation.ShortLabel(mode) })]);

        UpdateNoiseStatus(_noise);
        NoiseDescription = NoiseControlPresentation.Description(_noise.Current.Mode);
        OnPropertyChanged(nameof(OutsideSound));
        ApplyNoiseLevels(_noise);
    }

    /// <summary>How much of the outside world the earbuds let in, for the rings behind them (the desktop's picture).</summary>
    public double OutsideSound => NoiseControlPresentation.OutsideSound(IsConnected ? _noise?.Current.Mode : null);

    [ObservableProperty]
    public partial string NoiseStatusText { get; set; } = "";

    /// <summary>What the mode that's on does, in a line under the row of modes.</summary>
    [ObservableProperty]
    public partial string NoiseDescription { get; set; } = "";

    /// <summary>What the curves are, when the earbuds reported any.</summary>
    public string EqIntroText => EqPresets.Any(p => p.HasCurve)
        ? "Presets stored on the earbuds. Low notes are on the left, high notes on the right."
        : "Presets stored on the earbuds";

    private void RefreshEq()
    {
        if (_eq is null)
        {
            return;
        }

        OptionViewModel.Update(EqPresets, [.. _eq.Presets.Select(preset =>
            new OptionViewModel(preset.Name, null, _eq.CurrentPresetId == preset.Id, () => SetAsync(ct => _eq.SetPresetAsync(preset.Id, ct))) { Gains = preset.Gains })]);
    }

    /// <summary>The desktop's wording: what is on, whether it can be changed here, and whether anybody tried that on a real pair.</summary>
    private void UpdateNoiseStatus(INoiseControlFeature noise)
    {
        var mode = noise.Current.Mode == NoiseMode.Off ? "Noise control is off" : $"{NoiseControlPresentation.Label(noise.Current.Mode)} is on";
        NoiseStatusText = _noiseCommands > 0 ? "Applying…"
            : noise.Access == CapabilityAccess.ReadOnly ? $"{mode}. Change it on your headphones."
            : noise.Verification == Verification.Unverified ? $"{mode}. Not tried on a real pair yet."
            : mode;
    }

    /// <summary>Some earbuds take seconds to switch and are then asked what they are doing, so the feature says how long to wait.</summary>
    private async Task SetNoiseAsync(Func<CancellationToken, Task<CommandResult>> command)
    {
        if (_noise is not { } noise)
        {
            return;
        }

        _noiseCommands++;
        UpdateNoiseStatus(noise);
        try
        {
            await SetAsync(command, noise.CommandTimeout);
        }
        finally
        {
            _noiseCommands--;
            UpdateNoiseStatus(noise);
        }
    }

    private async Task SetAsync(Func<CancellationToken, Task<CommandResult>> command, TimeSpan? timeout = null)
    {
        ErrorText = null;
        var result = await CommandRunner.RunAsync(command, timeout ?? CommandRunner.DefaultTimeout, _runtime.Time);
        if (!result.Succeeded)
        {
            ErrorText = result.UserMessage;
        }

        RefreshNoise();
        RefreshEq();
    }

    private static UI.Controls.ModeGlyphKind GlyphFor(NoiseMode mode) => mode switch
    {
        NoiseMode.NoiseCancelling => UI.Controls.ModeGlyphKind.Cancelling,
        NoiseMode.Adaptive => UI.Controls.ModeGlyphKind.Adaptive,
        NoiseMode.Transparency => UI.Controls.ModeGlyphKind.Transparency,
        _ => UI.Controls.ModeGlyphKind.Off,
    };
}
