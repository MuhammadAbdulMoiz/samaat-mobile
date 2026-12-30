using Avalonia;
using Avalonia.Controls;

namespace Samaat.Mobile.Views;

public partial class DeviceView : UserControl
{
    public DeviceView() => InitializeComponent();

    /// <summary>What the page's light gathers around (MainView, DeviceStage).</summary>
    public Visual StandsHere => FloorPlan;
}
