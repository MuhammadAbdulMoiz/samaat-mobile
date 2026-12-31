using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Samaat.Mobile.Simulation;
using Samaat.Mobile.ViewModels;
using Samaat.Mobile.Views;

namespace Samaat.Mobile.Tests.Apple;

public sealed class SafeAreaTests
{
    [AvaloniaFact]
    public void TheNotch_IsKeptClearOfOnce()
    {
        // Avalonia adds the same room again by itself unless told not to, as the first pictures from an iPhone showed.
        using var main = new MainViewModel(SimulatedMobile.Create(), a => a());
        var view = new MainView { DataContext = main };
        var window = new Window { Width = 402, Height = 874, Content = view };
        window.Show();

        view.ApplySafeArea(new Thickness(0, 62, 0, 34));

        Assert.False(TopLevel.GetAutoSafeAreaPadding(view));
        Assert.Equal(new Thickness(0, 62, 0, 0), view.FindControl<Grid>("Root")!.Margin);
        Assert.True(view.FindControl<Border>("NavBar")!.Padding.Bottom >= 34);
        window.Close();
    }
}
