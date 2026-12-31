using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Samaat.Core.Settings;
using Samaat.Mobile.Runtime;
using Samaat.Mobile.Simulation;
using Samaat.Mobile.ViewModels;
using Samaat.Mobile.Views;
using Samaat.UI.Controls;

namespace Samaat.Mobile.Tests;

/// <summary>
/// The phone's motion, after the desktop's review-animations fixes: the battery ring jumps when the device changes and
/// glides only for the same device, and the phone's "remove animations" setting stops every movement.
/// </summary>
public sealed class MotionTests : IAsyncLifetime
{
    private readonly MobileRuntime _runtime = SimulatedMobile.Create();
    private readonly MainViewModel _viewModel;
    private readonly MainView _view;
    private readonly Window _window;

    public MotionTests()
    {
        _viewModel = new MainViewModel(_runtime);
        _view = new MainView { DataContext = _viewModel };
        _window = new Window { Width = 412, Height = 892, Content = _view };
        _window.Show();
    }

    private NoMobilePlatform Platform => (NoMobilePlatform)_runtime.Platform;

    private static void Pump(int frames = 30)
    {
        for (var i = 0; i < frames; i++)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private async Task StartAsync()
    {
        await _viewModel.StartAsync();
        Pump();
    }

    private DeviceItemViewModel Device(string name) => _viewModel.Devices.Single(d => d.Name == name);

    private IEnumerable<ProgressBar> BusyBars() =>
        _window.GetVisualDescendants().OfType<ProgressBar>().Where(p => p.Classes.Contains("busy"));

    /// <summary>
    /// Switching from 81 % to 55 % must not play a 260 ms drain that never happened (the desktop's BatteryRing fix,
    /// checked where the phone uses it: one DeviceView whose data context is the open device).
    /// </summary>
    [AvaloniaFact]
    public async Task BatteryRing_JumpsToTheNewDevicesLevel_AndStillGlidesForTheSameDevice()
    {
        await StartAsync();
        var buds = Device("Simulated Buds Pro");
        var headset = Device("Simulated Headset");
        buds.LookOptions.Single(o => o.Label == "Unknown · single").Select.Execute(null);
        Assert.True(buds.ShowRing && headset.ShowRing);
        Assert.NotEqual(buds.SummaryPercent, headset.SummaryPercent);

        _viewModel.OpenCommand.Execute(buds);
        Pump();
        var ring = _window.GetVisualDescendants().OfType<BatteryRing>().Single(r => r.IsEffectivelyVisible);
        Assert.Equal(buds.SummaryPercent, ring.Value);

        _viewModel.GoBack();
        _viewModel.OpenCommand.Execute(headset);
        Pump(2); // two frames into a 260 ms glide the ring would still be far from the new level

        Assert.Equal(headset.SummaryPercent, ring.Value);
        Assert.NotEmpty(ring.Transitions!);
    }

    [AvaloniaFact]
    public async Task ReduceMotion_FromThePhone_StopsEveryMovement()
    {
        Platform.PrefersReducedMotion = true;
        await StartAsync();
        _viewModel.ShowComputerCommand.Execute(null);
        Pump();

        Assert.True(_viewModel.ReduceMotion);
        Assert.Contains("reduce-motion", _view.Classes);
        var busy = BusyBars().Where(b => b.IsEffectivelyVisible).ToList();
        Assert.NotEmpty(busy); // "Looking for computers…"
        Assert.All(busy, b => Assert.False(b.IsIndeterminate));
        Assert.All(_window.GetVisualDescendants().OfType<BatteryRing>(), r => Assert.Empty(r.Transitions ?? []));
    }

    /// <summary>Android's setting can change while Samaat is in the background; the activity re-reads it on resume.</summary>
    [AvaloniaFact]
    public async Task ReduceMotion_IsReadAgain_WhenThePhoneComesBack()
    {
        await StartAsync();
        _viewModel.ShowComputerCommand.Execute(null);
        Pump();
        Assert.All(BusyBars().Where(b => b.IsEffectivelyVisible), b => Assert.True(b.IsIndeterminate));

        Platform.PrefersReducedMotion = true;
        _viewModel.RefreshMotion();
        Pump();
        Assert.Contains("reduce-motion", _view.Classes);

        Platform.PrefersReducedMotion = false;
        _viewModel.RefreshMotion();
        Pump();
        Assert.DoesNotContain("reduce-motion", _view.Classes);
        Assert.All(BusyBars().Where(b => b.IsEffectivelyVisible), b => Assert.True(b.IsIndeterminate));
    }

    /// <summary>Samaat's own switch wins over the phone's setting, both ways, and stays after a restart.</summary>
    [AvaloniaFact]
    public async Task ReduceMotion_ChosenInSettings_WinsOverThePhone()
    {
        await StartAsync();
        var settings = _viewModel.Settings;
        Assert.False(settings.ReduceMotion);

        settings.ReduceMotion = true;
        Pump();
        Assert.True(_viewModel.ReduceMotion);
        Assert.DoesNotContain("motion", _view.Classes);

        _viewModel.RefreshMotion(); // the phone still says "animations on"
        Assert.True(_viewModel.ReduceMotion);

        settings.ReduceMotion = false;
        Platform.PrefersReducedMotion = true;
        _viewModel.RefreshMotion();
        Pump();
        Assert.False(_viewModel.ReduceMotion);
        Assert.Contains("motion", _view.Classes);
    }

    [AvaloniaFact]
    public void ReduceMotion_IsSaved_OnlyWhenChosen()
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "samaat-tests-" + Guid.NewGuid().ToString("N"), "settings.json");
        var settings = new SettingsViewModel(new SettingsStore(path), _ => { });
        settings.FollowPhoneMotion(true);
        Assert.True(settings.ReduceMotion);
        Assert.Null(new SettingsStore(path).Load().ReduceMotion);

        settings.ReduceMotion = false;

        var reopened = new SettingsViewModel(new SettingsStore(path), _ => { });
        reopened.FollowPhoneMotion(true);
        Assert.False(reopened.ReduceMotion);
    }

    /// <summary>Animations run on the real clock, so let them finish.</summary>
    private static async Task FinishAsync()
    {
        for (var i = 0; i < 12; i++)
        {
            await Task.Delay(50);
            Pump(2);
        }
    }

    private Control VisiblePage() =>
        _window.GetVisualDescendants().OfType<Control>().Single(c => c.Classes.Contains("page") && c.IsEffectivelyVisible);

    [AvaloniaFact]
    public async Task Pages_OpenFromTheRight_GoBackFromTheLeft_AndSettleExactlyInPlace()
    {
        await StartAsync();
        await FinishAsync();

        _viewModel.OpenCommand.Execute(_viewModel.Devices[0]);
        Pump(1);
        Assert.True(Motion.GetSlide(VisiblePage()) > 0);
        await FinishAsync();
        AssertInPlace(VisiblePage());

        _viewModel.GoBack();
        Pump(1);
        Assert.True(Motion.GetSlide(VisiblePage()) < 0);
        await FinishAsync();
        AssertInPlace(VisiblePage());

        _viewModel.ShowSettingsCommand.Execute(null);
        Pump(1);
        Assert.Equal(0, Motion.GetSlide(VisiblePage()));
        Assert.True(Motion.GetRise(VisiblePage()) > 0);
        await FinishAsync();
        AssertInPlace(VisiblePage());
    }

    private static void AssertInPlace(Control page)
    {
        Assert.Equal(1, page.Opacity);
        Assert.Null(page.RenderTransform);
    }

    [AvaloniaFact]
    public async Task Pages_WithReducedMotion_AreThereAtOnce()
    {
        Platform.PrefersReducedMotion = true;
        await StartAsync();

        _viewModel.OpenCommand.Execute(_viewModel.Devices[0]);
        Pump(1);

        AssertInPlace(VisiblePage());
    }

    [AvaloniaFact]
    public async Task SwitchKnob_EndsOnTheSideThatMatches()
    {
        await StartAsync();
        _viewModel.ShowSettingsCommand.Execute(null);
        _viewModel.Settings.IncludeCase = !_viewModel.Settings.IncludeCase;
        await FinishAsync();

        var switches = _window.GetVisualDescendants().OfType<ToggleSwitch>().Where(s => s.IsEffectivelyVisible).ToList();
        Assert.True(switches.Count >= 3);
        foreach (var toggle in switches)
        {
            Assert.True(toggle.Bounds.Height >= 44, "a switch is a touch target");
            var knob = toggle.GetVisualDescendants().OfType<Ellipse>().Single(e => e.Name == "Knob");
            var track = toggle.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Track");
            Assert.Equal(toggle.IsChecked == true, knob.TranslatePoint(new Point(9, 9), track)!.Value.X > track.Bounds.Width / 2);
        }
    }

    /// <summary>A page opens at its top; going back returns to where you were.</summary>
    [AvaloniaFact]
    public async Task ScrollPosition_BelongsToThePage()
    {
        _window.Height = 420;
        Platform.PrefersReducedMotion = true;
        await StartAsync();
        var scroller = _view.FindControl<ScrollViewer>("Scroller")!;
        _viewModel.OpenCommand.Execute(Device("Simulated Buds Pro"));
        Pump();
        scroller.Offset = new Vector(0, 300);
        Pump();
        Assert.Equal(300, scroller.Offset.Y);

        _viewModel.SelectedDevice!.OpenDiagnosticsCommand.Execute(null);
        Pump();
        Assert.True(_viewModel.ShowDiagnostics);
        Assert.Equal(0, scroller.Offset.Y);

        _viewModel.GoBack();
        Pump();
        Assert.True(_viewModel.ShowDevice);
        Assert.Equal(300, scroller.Offset.Y);

        _viewModel.ShowSettingsCommand.Execute(null);
        Pump();
        Assert.Equal(0, scroller.Offset.Y);
    }

    /// <summary>Choosing a mode used to rebuild every row, which dropped the screen reader's place each time.</summary>
    [AvaloniaFact]
    public async Task ChoosingANoiseMode_KeepsTheRows_AndMovesTheRings()
    {
        Platform.PrefersReducedMotion = true;
        await StartAsync();
        var buds = _viewModel.Devices.First(d => d is { IsNoiseSelector: true });
        await buds.ConnectCommand.ExecuteAsync(null);
        _viewModel.OpenCommand.Execute(buds);
        Pump();
        var rows = buds.NoiseModes.ToList();
        var waves = _window.GetVisualDescendants().OfType<LitStage>().Single(w => w is { IsEffectivelyVisible: true, Anchor: not null });

        var other = rows.First(r => !r.IsSelected && r.Label == "Transparency");
        await other.SelectCommand.ExecuteAsync(null);
        Pump();
        Assert.Equal(rows, buds.NoiseModes);
        Assert.Same(other, buds.NoiseModes.Single(r => r.IsSelected));
        Assert.Equal(1, waves.Reach);

        await rows.Single(r => r.Label == "Noise cancelling").SelectCommand.ExecuteAsync(null);
        Pump();
        Assert.True(waves.Reach < 0.5);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _window.Close();
        _viewModel.Dispose();
        await _runtime.DisposeAsync();
    }
}
