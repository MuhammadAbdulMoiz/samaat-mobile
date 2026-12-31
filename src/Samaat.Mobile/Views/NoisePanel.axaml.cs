using Avalonia.Controls;
using Samaat.Mobile.ViewModels;

namespace Samaat.Mobile.Views;

public partial class NoisePanel : UserControl
{
    /// <summary>The room a key needs for its picture beside its word; the desktop's 116 at the phone's text size.</summary>
    private const double KeyWidth = 128;

    public NoisePanel()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Fit();
        DataContextChanged += (_, _) => Fit();
    }

    // Too narrow for every key to have its picture beside its word: all of them put it on top, so the row stays one row.
    private void Fit() =>
        Classes.Set("narrow", Bounds.Width > 0 && DataContext is DeviceItemViewModel device && Bounds.Width - 40 < KeyWidth * device.NoiseModes.Count);
}
