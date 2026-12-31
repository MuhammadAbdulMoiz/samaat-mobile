using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Samaat.UI.Help;

namespace Samaat.Mobile.ViewModels;

// Help, one tap away from every tab. Back returns to the tab it was opened from.
public sealed partial class MainViewModel
{
    public HelpViewModel Help { get; } = new(HelpFor.Phone);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowHelp), nameof(CanOpenHelp), nameof(ShowDeviceList), nameof(ShowEmpty), nameof(ShowLooking), nameof(ShowBlocked), nameof(ShowBanner),
        nameof(ShowComputerPage), nameof(ShowSettingsPage), nameof(Title), nameof(HasLongTitle), nameof(CanGoBack), nameof(ShowBrand))]
    public partial bool IsHelpOpen { get; private set; }

    public bool ShowHelp => IsHelpOpen;

    public bool ShowComputerPage => IsComputer && !IsHelpOpen;

    public bool ShowSettingsPage => IsSettings && !IsHelpOpen;

    /// <summary>On the tabs themselves; a device's page keeps its header for the device.</summary>
    public bool CanOpenHelp => !CanGoBack;

    [RelayCommand]
    private void OpenHelp()
    {
        LastMove = PageMove.Deeper;
        IsHelpOpen = true;
    }
}
