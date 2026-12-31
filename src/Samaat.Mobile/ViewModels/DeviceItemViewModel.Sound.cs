using System.Collections.ObjectModel;
using Samaat.Core.Commands;

namespace Samaat.Mobile.ViewModels;

// Sound: the EQ presets stored on the earbuds. Noise control is in DeviceItemViewModel.NoiseModes.cs and .NoiseLevels.cs.
public sealed partial class DeviceItemViewModel
{
    public bool HasEq => _eq is not null && _eq.Presets.Count > 0;

    public bool CanControlEq => IsConnected && HasEq;

    public ObservableCollection<OptionViewModel> EqPresets { get; } = [];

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
}
