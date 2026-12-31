using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Samaat.Core.Capabilities;
using Samaat.Core.Commands;
using Samaat.Core.Drivers;
using Samaat.Core.NoiseControl;
using Samaat.UI.Controls;

namespace Samaat.Mobile.ViewModels;

// Noise control modes. A choice shows at once and is only outlined until the earbuds confirm it; if they don't, their own
// mode comes back with a way to try again. The same behaviour as the desktop's
// external/samaat.io/src/Samaat.App/Features/Sound/NoiseControlViewModel.cs. Levels and extras are in DeviceItemViewModel.NoiseLevels.cs.
public sealed partial class DeviceItemViewModel
{
    private int _noiseCommands;
    private int _noiseSwitches; // numbers each choice, so an older one's answer can be told from the newest one's
    private NoiseMode? _wantedNoise; // chosen but not confirmed yet
    private NoiseMode? _failedNoise; // what "Try again" sends
    private NoiseMode _failedNoiseOn; // what the earbuds were on when it failed

    public bool HasNoise => _noise is not null && _noise.Options.Modes.Count > 0;

    public NoiseControlLayout NoiseLayout => NoiseControlPresentation.LayoutFor(_noise?.Options);

    public bool IsNoiseUnavailable => NoiseLayout == NoiseControlLayout.None;

    public bool IsNoiseToggle => NoiseLayout == NoiseControlLayout.Toggle;

    public bool IsNoiseSelector => NoiseLayout == NoiseControlLayout.Selector;

    public string NoiseUnavailableTitle => DriverRetry.WaitsForConnection(Device) ? "Connect to use noise control"
        : DriverRetry.IsRetrying(Device) ? "Noise control isn't ready yet"
        : DriverRetry.GaveUp(Device) ? "Couldn't read noise control"
        : "Noise control unavailable";

    public string NoiseUnavailableText => DriverRetry.WaitsForConnection(Device) ? "Connect your earbuds and Samaat will read noise control from them."
        : DriverRetry.IsRetrying(Device) ? "Your earbuds haven't answered Samaat yet. It tries again by itself."
        : DriverRetry.GaveUp(Device) ? "Your earbuds didn't answer Samaat. Refresh your devices on the list, or reconnect them, to try again."
        : _noise is null
        ? _runtime.Platform.Words.NoNoiseControl
        : "This model doesn't have noise control.";

    /// <summary>Connected, and the device lets Samaat change its noise control (not read-only).</summary>
    public bool CanControlNoise => IsConnected && _noise is not null && _noise.Access != CapabilityAccess.ReadOnly;

    public ObservableCollection<OptionViewModel> NoiseModes { get; } = [];

    /// <summary>On the list, several devices have the same four keys: this says whose they are.</summary>
    public string NoiseGroupName => $"Noise control for {Name}";

    /// <summary>The mode in the row: the newest choice, or what the earbuds are on.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoiseDescription), nameof(NoiseCaption), nameof(NoiseReach), nameof(NoiseFollows), nameof(OutsideSound))]
    public partial NoiseMode NoiseChoice { get; private set; }

    /// <summary>A mode was chosen and the earbuds haven't confirmed it: its key is only outlined until they do.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNoiseSure))]
    public partial bool IsNoiseSwitching { get; private set; }

    /// <summary>The mode in the row is what the earbuds are on: not still being switched, and not the last one before they left.</summary>
    public bool IsNoiseSure => IsConnected && !IsNoiseSwitching;

    /// <summary>How much of the outside world the earbuds let in, for the rings behind them (the desktop's picture).</summary>
    public double OutsideSound => NoiseControlPresentation.OutsideSound(IsConnected && _noise is not null ? NoiseChoice : null);

    /// <summary>The same for the mode in the row, also while the earbuds are away: the picture over the keys always fits the chosen one.</summary>
    public double NoiseReach => NoiseControlPresentation.OutsideSound(NoiseChoice);

    /// <summary>What gets in comes and goes with the noise.</summary>
    public bool NoiseFollows => NoiseChoice == NoiseMode.Adaptive;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoiseCaption))]
    public partial string NoiseStatusText { get; set; } = "";

    /// <summary>What the mode in the row does.</summary>
    public string NoiseDescription => NoiseControlPresentation.Description(NoiseChoice);

    /// <summary>Beside the title: what the mode does, or why it can't be changed right now, or that nobody tried it on a real pair.</summary>
    public string NoiseCaption => !CanControlNoise || _noiseCommands > 0 ? NoiseStatusText.TrimEnd('.')
        : _noise?.Verification == Verification.Unverified ? "Not tried on a real pair yet"
        : NoiseDescription;

    /// <summary>Why a mode didn't come on; gone with the next choice, or once the earbuds change their mode after all.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoiseError), nameof(CardErrorText), nameof(HasCardError))]
    public partial string? NoiseError { get; private set; }

    public bool HasNoiseError => NoiseError is not null;

    /// <summary>A mode didn't come on, and sending it again makes sense.</summary>
    [ObservableProperty]
    public partial bool CanTryNoiseAgain { get; private set; }

    [RelayCommand]
    private Task TryNoiseAgainAsync() => _failedNoise is { } mode ? SelectNoiseAsync(mode) : Task.CompletedTask;

    private Task SelectNoiseAsync(NoiseMode mode)
    {
        if (_noise is not { } noise || (mode == NoiseChoice && IsNoiseSure && !HasNoiseError))
        {
            return Task.CompletedTask; // nothing to change
        }

        _wantedNoise = mode;
        IsNoiseSwitching = true;
        ShowNoiseMode(noise, mode);
        return SwitchNoiseAsync(noise, mode, ++_noiseSwitches);
    }

    private async Task SwitchNoiseAsync(INoiseControlFeature noise, NoiseMode mode, int number)
    {
        var result = await SendNoiseAsync(noise, ct => noise.SetModeAsync(mode, ct));
        if (number != _noiseSwitches)
        {
            return; // a newer choice is on its way, and its answer is the one that counts
        }

        _wantedNoise = null;
        IsNoiseSwitching = false;
        if (!result.Succeeded)
        {
            NoiseError = mode == NoiseMode.Off
                ? $"Couldn't turn noise control off. {result.UserMessage}"
                : $"Couldn't switch to {NoiseControlPresentation.Label(mode).ToLowerInvariant()}. {result.UserMessage}";
            (_failedNoise, _failedNoiseOn) = (mode, noise.Current.Mode);
            CanTryNoiseAgain = CanControlNoise && result.Status != CommandStatus.Unsupported;
        }

        RefreshNoise();
    }

    /// <summary>A level or an extra: the control already shows it, so only a failure says something.</summary>
    private async Task SetNoiseAsync(Func<CancellationToken, Task<CommandResult>> command)
    {
        if (_noise is not { } noise)
        {
            return;
        }

        var result = await SendNoiseAsync(noise, command);
        if (!result.Succeeded)
        {
            NoiseError = result.UserMessage;
        }

        RefreshNoise();
    }

    /// <summary>Some earbuds take seconds to switch and are then asked what they are doing, so the feature says how long to wait.</summary>
    private async Task<CommandResult> SendNoiseAsync(INoiseControlFeature noise, Func<CancellationToken, Task<CommandResult>> command)
    {
        ErrorText = null;
        ForgetNoiseFailure();
        _noiseCommands++;
        UpdateNoiseStatus(noise);
        try
        {
            return await CommandRunner.RunAsync(Device.Identity.Id, "Noise control change", command, noise.CommandTimeout, _runtime.Time);
        }
        finally
        {
            _noiseCommands--;
            UpdateNoiseStatus(noise);
        }
    }

    private void ForgetNoiseFailure()
    {
        NoiseError = null;
        CanTryNoiseAgain = false;
        _failedNoise = null;
    }

    private void OnNoiseReported()
    {
        if (_failedNoise is not null && _noise!.Current.Mode != _failedNoiseOn)
        {
            ForgetNoiseFailure(); // the answer came late after all, or the mode was changed on the earbuds
        }

        RefreshNoise();
    }

    /// <summary>All of it was about a link that is gone. A late answer to the last choice counts for nothing now.</summary>
    private void DropNoiseChoice()
    {
        _noiseSwitches++;
        _wantedNoise = null;
        IsNoiseSwitching = false;
        ForgetNoiseFailure();
    }

    private void RefreshNoise()
    {
        if (_noise is not { } noise)
        {
            return;
        }

        OptionViewModel.Update(NoiseModes, [.. NoiseControlPresentation.OrderedModes(noise.Options)
            .Select(mode => new OptionViewModel(
                NoiseControlPresentation.Label(mode),
                NoiseControlPresentation.Description(mode),
                (_wantedNoise ?? noise.Current.Mode) == mode,
                () => SelectNoiseAsync(mode),
                mode switch
                {
                    NoiseMode.NoiseCancelling => "Icon.NoiseCancelling",
                    NoiseMode.Adaptive => "Icon.Adaptive",
                    NoiseMode.Transparency => "Icon.Transparency",
                    _ => "Icon.CircleOff",
                },
                keepsAnswering: true) { Glyph = GlyphFor(mode), ShortLabel = NoiseControlPresentation.ShortLabel(mode) })]);
        ShowNoiseMode(noise, _wantedNoise ?? noise.Current.Mode);
        ApplyNoiseLevels(noise);
        OnPropertyChanged(nameof(IsNoiseSure));
        OnPropertyChanged(nameof(OutsideSound));
        UpdateNoiseStatus(noise);
    }

    private void ShowNoiseMode(INoiseControlFeature noise, NoiseMode mode)
    {
        NoiseChoice = mode;
        var label = NoiseControlPresentation.Label(mode);
        foreach (var option in NoiseModes)
        {
            option.IsSelected = option.Label == label;
        }

        ShowAncLevel = NoiseControlPresentation.ShowsAncLevel(noise.Options, mode);
        ShowAmbientLevel = NoiseControlPresentation.ShowsAmbientLevel(noise.Options, mode);
    }

    /// <summary>The desktop's wording: what is on, whether it can be changed here, and whether anybody tried that on a real pair.</summary>
    private void UpdateNoiseStatus(INoiseControlFeature noise)
    {
        var label = NoiseControlPresentation.Label(NoiseChoice);
        var mode = NoiseChoice == NoiseMode.Off ? "Noise control is off" : $"{label} is on";
        NoiseStatusText = IsNoiseUnavailable ? ""
            : !IsConnected ? "Connect your earbuds to change noise control."
            : IsNoiseSwitching ? NoiseChoice == NoiseMode.Off ? "Turning noise control off…" : $"Switching to {label.ToLowerInvariant()}…"
            : _noiseCommands > 0 ? "Applying…"
            : noise.Access == CapabilityAccess.ReadOnly ? $"{mode}. Change it on your headphones."
            : noise.Verification == Verification.Unverified ? $"{mode}. Not tried on a real pair yet."
            : mode;
        OnPropertyChanged(nameof(NoiseCaption)); // it also depends on what is under way
    }

    private static ModeGlyphKind GlyphFor(NoiseMode mode) => mode switch
    {
        NoiseMode.NoiseCancelling => ModeGlyphKind.Cancelling,
        NoiseMode.Adaptive => ModeGlyphKind.Adaptive,
        NoiseMode.Transparency => ModeGlyphKind.Transparency,
        _ => ModeGlyphKind.Off,
    };
}
