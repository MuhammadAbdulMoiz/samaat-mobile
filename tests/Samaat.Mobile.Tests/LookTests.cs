using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Samaat.Core.Devices;
using Samaat.Core.Settings;
using Samaat.Mobile.Runtime;
using Samaat.Mobile.Simulation;
using Samaat.Mobile.ViewModels;
using Samaat.Mobile.Views;
using Samaat.Simulator;
using Samaat.UI.Controls;

namespace Samaat.Mobile.Tests;

/// <summary>"Change look" on the phone: one list at a time, colours, and a picture of one's own.</summary>
public sealed class LookTests : IAsyncLifetime
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "samaat-tests-" + Guid.NewGuid().ToString("N"));
    private readonly MobileRuntime _runtime;
    private readonly MainViewModel _viewModel;
    private readonly MainView _view;
    private readonly Window _window;

    public LookTests()
    {
        _runtime = SimulatedMobile.Create(settings: new SettingsStore(Path.Combine(_folder, "settings.json")));
        _viewModel = new MainViewModel(_runtime);
        _view = new MainView { DataContext = _viewModel };
        _window = new Window { Width = 412, Height = 892, Content = _view };
        _window.Show();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _window.Close();
        _viewModel.Dispose();
        await _runtime.DisposeAsync();
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    internal static void Pick(DeviceItemViewModel device, params string[] path)
    {
        foreach (var label in path)
        {
            device.LookOptions.Single(o => o.Label == label && !o.IsBack).Select.Execute(null);
        }
    }

    private static void Pump(int frames = 3)
    {
        for (var i = 0; i < frames; i++)
        {
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private async Task<DeviceItemViewModel> BudsAsync()
    {
        await _viewModel.StartAsync();
        Pump();
        return _viewModel.Devices.Single(d => d.Name == "Simulated Buds Pro");
    }

    [AvaloniaFact]
    public async Task Menu_OpensAGroupInPlace_AndLeadsBack()
    {
        var buds = await BudsAsync();

        Pick(buds, "Another model");
        Assert.True(buds.LookOptions[0].IsBack && buds.LookOptions[0].KeepsOpen);
        Assert.All(buds.LookOptions.Skip(1), o => Assert.True(o.IsGroup && o.KeepsOpen, o.Label));

        Pick(buds, "HUAWEI");
        Assert.Equal("Back from HUAWEI", buds.LookOptions[0].AccessibleName);
        Assert.Contains(buds.LookOptions, o => o is { Label: "HUAWEI FreeBuds 7", KeepsOpen: false });

        buds.LookOptions[0].Select.Execute(null);
        Assert.Contains(buds.LookOptions, o => o.Label == "Bose");
        buds.LookOptions[0].Select.Execute(null);
        Assert.Equal("Automatic", buds.LookOptions[0].Label);

        Pick(buds, "Another model", "HUAWEI");
        buds.IsLookMenuOpen = false; // the menu closed halfway
        Assert.Equal("Automatic", buds.LookOptions[0].Label);
    }

    [AvaloniaFact]
    public async Task TappingAGroup_KeepsTheMenuOpen_AndAModelClosesIt()
    {
        var buds = await BudsAsync();
        _viewModel.OpenCommand.Execute(buds);
        Pump(30);
        var key = _view.GetVisualDescendants().OfType<Button>().Single(b => b is { Flyout: MenuFlyout, IsEffectivelyVisible: true });
        key.Flyout!.ShowAt(key);
        Pump(10);

        void Tap(string label)
        {
            var item = _window.GetVisualDescendants().OfType<MenuItem>().Single(m => m.DataContext is LookOptionViewModel { IsBack: false } o && o.Label == label);
            var at = item.TranslatePoint(new Point(item.Bounds.Width / 2, item.Bounds.Height / 2), _window)!.Value;
            _window.MouseDown(at, Avalonia.Input.MouseButton.Left);
            _window.MouseUp(at, Avalonia.Input.MouseButton.Left);
            Pump(10);
        }

        Tap("Another model");
        Assert.True(key.Flyout.IsOpen);
        Tap("Audionic");
        Assert.True(key.Flyout.IsOpen);
        Tap("Audionic ParadoX-E");
        Assert.False(key.Flyout.IsOpen);
        Assert.True(buds.ShowArtworkParts);
        Assert.Equal("Automatic", buds.LookOptions[0].Label);
    }

    [AvaloniaFact]
    public async Task Colours_ComeWithTheModel_AndAreRemembered()
    {
        var buds = await BudsAsync();
        Pick(buds, "Another model", "HUAWEI", "HUAWEI FreeBuds 7");
        var first = buds.Pieces[0].Photo;

        Pick(buds, "Purple");

        Assert.NotSame(first, buds.Pieces[0].Photo);
        Assert.Equal("huawei.freebuds-7#purple", _runtime.Looks.Get(buds.Device.Identity.Id));
        Assert.True(buds.LookOptions.Single(o => o.Label == "Purple") is { ShowsRing: true, ShowsTick: false });
    }

    [AvaloniaFact]
    public async Task OwnPhoto_IsKeptOnThePhone_AndCanBeRemoved()
    {
        var buds = await BudsAsync();
        var photo = Path.Combine(AppContext.BaseDirectory, "devices", "audionic", "paradox-e.webp");
        _runtime.PickPicture = () => Task.FromResult<Stream?>(File.OpenRead(photo));

        await buds.ChooseOwnPictureAsync();

        Assert.True(buds.HasArtworkImage && buds.ShowRing);
        Assert.Equal("own", _runtime.Looks.Get(buds.Device.Identity.Id));
        Assert.Single(Directory.GetFiles(Path.Combine(_folder, "pictures")));

        _runtime.PickPicture = () => Task.FromResult<Stream?>(new MemoryStream([1, 2, 3])); // not a picture: nothing changes
        await buds.ChooseOwnPictureAsync();
        Assert.True(buds.HasArtworkImage);
        Assert.Equal("Samaat can't read that file. Choose a JPG, PNG or WebP picture.", _viewModel.Message);

        Pick(buds, "Remove your photo");
        Assert.Empty(Directory.GetFiles(Path.Combine(_folder, "pictures")));
        Assert.Null(_runtime.Looks.Get(buds.Device.Identity.Id));
        Assert.True(buds.ShowArtworkParts); // the matched model's own
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Connecting_BringsTheBudsOutOfTheirCase(bool reduceMotion)
    {
        ((NoMobilePlatform)_runtime.Platform).PrefersReducedMotion = reduceMotion;
        var buds = await BudsAsync();
        Pick(buds, "Another model", "HUAWEI", "HUAWEI FreeBuds 7");
        _viewModel.OpenCommand.Execute(buds);
        var simulated = (SimulatedEarbudDevice)buds.Device;
        simulated.SetConnected(false);
        Pump();
        StandingImage Bud(string side) => _view.GetVisualDescendants().OfType<Panel>().Single(p => p.Classes.Contains("standing") && p.Classes.Contains(side) && p.IsEffectivelyVisible)
            .Children.OfType<StandingImage>().Single();

        simulated.SetConnected(true);
        Pump();
        Assert.Equal(!reduceMotion, Motion.GetSlide(Bud("left")) > 50 && Motion.GetSlide(Bud("right")) < -50);

        for (var i = 0; i < 24; i++)
        {
            await Task.Delay(50);
            Pump(1);
        }

        Assert.Null(Bud("left").RenderTransform);
        Assert.Equal(1, Bud("right").Opacity);
    }
}
