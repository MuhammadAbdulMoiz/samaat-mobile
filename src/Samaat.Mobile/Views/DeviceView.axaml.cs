using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Samaat.Mobile.Views;

public partial class DeviceView : UserControl
{
    public DeviceView() => InitializeComponent();

    /// <summary>What the page's light gathers around (MainView, DeviceStage).</summary>
    public Visual StandsHere => FloorPlan;

    /// <summary>Where the keyboard's place goes back to when the sheet about the link closes (MainView).</summary>
    public Control LinkKey => LinkChip;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && !IsVisible)
        {
            Turner?.Rest(); // nothing turns behind another page
        }
    }

    private void OnTurnAround(object? sender, RoutedEventArgs e) => FloorPlan.TurnAround();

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
