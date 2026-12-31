using Avalonia;
using Avalonia.Controls;

namespace Samaat.Mobile.Views;

public partial class DeviceView : UserControl
{
    public DeviceView() => InitializeComponent();

    /// <summary>What the page's light gathers around (MainView, DeviceStage).</summary>
    public Visual StandsHere => FloorPlan;

    private void OnLooksOpened(object? sender, EventArgs e) => SetLooksOpen(true);

    private void OnLooksClosed(object? sender, EventArgs e) => SetLooksOpen(false);

    private void SetLooksOpen(bool open)
    {
        if (DataContext is ViewModels.DeviceItemViewModel device)
        {
            device.IsLookMenuOpen = open;
        }
    }
}
