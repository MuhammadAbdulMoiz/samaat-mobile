using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Samaat.Core.Settings;
using Samaat.Mobile.Runtime;
using Samaat.Mobile.Simulation;
using Samaat.Mobile.ViewModels;
using Samaat.Mobile.Views;
using Samaat.UI.Controls;

namespace Samaat.Mobile.Tests;

/// <summary>What the app rule book asked of the phone (samaat.io's docs/design/app-rules.md): help, swipes, a card that grows, an outline while looking.</summary>
public sealed class AppRulesTests : IAsyncLifetime
{
    private readonly MobileRuntime _runtime = SimulatedMobile.Create();
    private readonly MainViewModel _viewModel;
    private readonly MainView _view;
    private readonly Window _window;

    public AppRulesTests()
    {
        _viewModel = new MainViewModel(_runtime);
        _view = new MainView { DataContext = _viewModel };
        _window = new Window { Width = 412, Height = 892, Content = _view };
        _window.Show();
    }

    private static void Pump(int frames = 6)
    {
        for (var i = 0; i < frames; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }

        Dispatcher.UIThread.RunJobs();
    }

    private static async Task WaitAsync(Func<bool> done, int milliseconds = 5000)
    {
        for (var passed = 0; passed < milliseconds && !done(); passed += 20)
        {
            await Task.Delay(20);
            Pump(1);
        }

        Assert.True(done());
    }

    private async Task StartAsync(bool still = true)
    {
        _viewModel.Settings.ReduceMotion = still;
        await _viewModel.StartAsync();
        Pump();
    }

    private T Named<T>(string name) where T : Control => _window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private void Save(string name, int frames = 6)
    {
        Pump(frames);
        var frame = _window.CaptureRenderedFrame();
        Assert.NotNull(frame);
        if (Environment.GetEnvironmentVariable("SAMAAT_SCREENSHOTS") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            frame!.Save(Path.Combine(folder, $"mobile-{name}.png"));
        }
    }

    /// <summary>
    /// A finger on the screen, through the same door a real touch comes in by: the headless window has calls for a mouse
    /// only, and Avalonia keeps its raw touch types out of the public API.
    /// </summary>
    private sealed class Finger(Window window)
    {
        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly Assembly Base = typeof(InputElement).Assembly;
        private static readonly Type Kind = Base.GetType("Avalonia.Input.Raw.RawPointerEventType", true)!;
        private static readonly Type Touch = Base.GetType("Avalonia.Input.Raw.RawTouchEventArgs", true)!;

        private readonly object _device = Activator.CreateInstance(Base.GetType("Avalonia.Input.TouchDevice", true)!)!;
        private ulong _time = 1000;

        public void Down(Point at) => Send("TouchBegin", at);

        public void Move(Point to) => Send("TouchUpdate", to);

        public void Up(Point at) => Send("TouchEnd", at);

        private void Send(string kind, Point at)
        {
            var args = Touch.GetConstructors(Any).First(c => c.GetParameters() is { Length: 7 } p && p[4].ParameterType == typeof(Point))
                .Invoke([_device, _time += 16, window, Enum.Parse(Kind, kind), at, RawInputModifiers.None, 7L]);
            var platform = typeof(TopLevel).GetProperty("PlatformImpl", Any)!.GetValue(window)!;
            var input = (Delegate)platform.GetType().GetProperty("Input", Any)!.GetValue(platform)!;
            input.DynamicInvoke(args);
            Dispatcher.UIThread.RunJobs();
        }
    }

    [AvaloniaFact]
    public async Task Help_OpensFromEveryTab_AndBackReturnsThere()
    {
        await StartAsync();
        foreach (var show in new[] { _viewModel.ShowEarbudsCommand, _viewModel.ShowComputerCommand, _viewModel.ShowSettingsCommand })
        {
            show.Execute(null);
            Pump();
            var title = _viewModel.Title;
            Assert.True(Named<Button>("HelpButton").IsEffectivelyVisible);
            _viewModel.OpenHelpCommand.Execute(null);
            Pump();
            Assert.Equal("Help", _viewModel.Title);
            Assert.True(Named<HelpView>("HelpPage").IsEffectivelyVisible);
            Assert.False(_viewModel.ShowDeviceList || _viewModel.ShowComputerPage || _viewModel.ShowSettingsPage || _viewModel.ShowEmpty);
            Assert.False(Named<Button>("HelpButton").IsEffectivelyVisible);
            Assert.True(_viewModel.GoBack());
            Assert.Equal(title, _viewModel.Title);
        }

        _viewModel.OpenHelpCommand.Execute(null);
        Save("help");
        _viewModel.Help.Search = "wind9 zz";
        Save("help-none");
        _viewModel.Help.Search = "battery";
        Pump();
        _window.GetVisualDescendants().OfType<Expander>().First(x => x.IsEffectivelyVisible).IsExpanded = true;
        Save("help-search");
        _viewModel.ShowSettingsCommand.Execute(null); // the tab it was opened from closes it too
        Assert.False(_viewModel.IsHelpOpen);
        Assert.Equal("Settings", _viewModel.Title);
    }

    [AvaloniaFact]
    public async Task Swiping_ConnectsOrDisconnects_OnlyPastThePoint_AndTheRowComesBack()
    {
        await StartAsync();
        var device = _viewModel.Devices.First(d => d.ShowDisconnect);
        var row = _window.GetVisualDescendants().OfType<SwipeRow>().First(r => r.DataContext == device);
        var start = row.TranslatePoint(new Point(300, 40), _window)!.Value;

        // Not far enough: nothing happens, and it is no tap either.
        var finger = new Finger(_window);
        finger.Down(start);
        finger.Move(start + new Point(-30, 2));
        finger.Move(start + new Point(-80, 4));
        Assert.True(Motion.GetSlide(row) < -50);
        Assert.False(row.IsPast);
        finger.Up(start + new Point(-80, 4));
        Pump();
        Assert.Equal(0, Motion.GetSlide(row));
        Assert.True(device.IsConnected);
        Assert.Null(_viewModel.SelectedDevice);

        // Up and down is the list's.
        finger = new Finger(_window);
        finger.Down(start);
        finger.Move(start + new Point(-4, 30));
        finger.Move(start + new Point(-200, 40));
        Assert.Equal(0, Motion.GetSlide(row));
        finger.Up(start + new Point(-200, 40));
        Pump();
        Assert.True(device.IsConnected);

        // To the right there is nothing.
        finger = new Finger(_window);
        finger.Down(start);
        finger.Move(start + new Point(60, 0));
        Assert.Equal(0, Motion.GetSlide(row));
        finger.Up(start + new Point(60, 0)); // still on the card, so that was a tap
        _viewModel.GoBack();
        Pump();

        finger = new Finger(_window);
        finger.Down(start);
        finger.Move(start + new Point(-60, 2));
        finger.Move(start + new Point(-150, 2));
        Assert.True(row.IsPast);
        Save("swipe");
        finger.Up(start + new Point(-150, 2));
        await WaitAsync(() => !device.IsConnected);
        Assert.Equal(0, Motion.GetSlide(row));
        Assert.Equal("Connect", device.ToggleLinkText);
    }

    [AvaloniaFact]
    public async Task ATappedCard_GrowsIntoItsPage_AndLeavesNothingBehind()
    {
        await StartAsync(still: false);
        await Task.Delay(400);
        Pump();
        var card = _window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("deviceRow"));
        var at = card.TranslatePoint(new Point(120, 60), _window)!.Value;
        _window.MouseDown(at, MouseButton.Left);
        _window.MouseUp(at, MouseButton.Left);
        Assert.True(_viewModel.ShowDevice);
        var layer = OverlayLayer.GetOverlayLayer(_window)!;
        if (layer.Children.OfType<Reveal>().Any()) // a very slow computer goes without, as a slow phone does
        {
            Save("card-growing", frames: 2);
        }

        await WaitAsync(() => !layer.Children.OfType<Reveal>().Any());
        Assert.True(Named<DeviceView>("DevicePage").IsEffectivelyVisible);
        Assert.Equal(1, Named<DeviceView>("DevicePage").Opacity);
    }

    [AvaloniaFact]
    public async Task WhileACodeWaits_TheNavigationStepsBack()
    {
        await StartAsync();
        _viewModel.ShowComputerCommand.Execute(null);
        var bar = Named<Border>("NavBar");
        Pump();
        Assert.Equal(1, bar.Child!.Opacity);
        _viewModel.Computer.Code = "483 201";
        Pump();
        Assert.True(bar.Child!.Opacity < 0.5);
        _viewModel.OpenHelpCommand.Execute(null); // the question is out of sight, so nothing is dimmed for it
        Pump();
        Assert.Equal(1, bar.Child!.Opacity);
    }

    /// <summary>"No earbuds paired yet" was shown for a moment to people who have some.</summary>
    [AvaloniaFact]
    public async Task WhileLooking_TheOutlineShows_AndNobodyIsToldTheyHaveNone()
    {
        var saidNone = false;
        var looked = false;
        _viewModel.Settings.ReduceMotion = true;
        _viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.ShowLooking) && _viewModel.ShowLooking && !looked)
            {
                looked = true;
                Dispatcher.UIThread.Post(() => Save("looking"), DispatcherPriority.Send);
            }

            saidNone |= looked && _viewModel.ShowEmpty;
        };
        await _viewModel.StartAsync();
        Pump();
        Assert.True(looked);
        Assert.False(saidNone);
        Assert.False(_viewModel.ShowLooking);
        Assert.True(_viewModel.ShowDeviceList);
    }

    [AvaloniaFact]
    public async Task PullingPastTheEnd_GivesALittle_AndSpringsBack()
    {
        await StartAsync(still: false);
        await Task.Delay(300);
        Pump();
        var scroller = Named<ScrollViewer>("Scroller");
        var content = (Visual)scroller.Content!;
        var presenter = scroller.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ScrollContentPresenter>().First();
        for (var i = 0; i < 40; i++)
        {
            presenter.RaiseEvent(new ScrollGestureEventArgs(1, new Vector(0, -30)));
        }

        Assert.InRange(Motion.GetRise(content), 20, EdgeStretch.Most);
        presenter.RaiseEvent(new ScrollGestureEndedEventArgs(1));
        await WaitAsync(() => Motion.GetRise(content) == 0);

        _viewModel.Settings.ReduceMotion = true;
        Pump();
        presenter.RaiseEvent(new ScrollGestureEventArgs(2, new Vector(0, -30)));
        Assert.Equal(0, Motion.GetRise(content));
    }

    [AvaloniaFact]
    public async Task Settings_NameWhoseWorkIsInside_AndTheLicencesAreInTheApp()
    {
        await StartAsync();
        _viewModel.ShowSettingsCommand.Execute(null);
        Pump();
        var credits = Named<Expander>("Credits");
        credits.IsExpanded = true;
        Pump();
        credits.BringIntoView();
        Named<ScrollViewer>("Scroller").ScrollToEnd();
        Save("credits");
        Assert.Contains(_window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Avalonia" && t.IsEffectivelyVisible);
        Assert.True(AssetLoader.Exists(new Uri("avares://Samaat.UI/Legal/THIRD_PARTY_NOTICES.md")));
        Assert.True(AssetLoader.Exists(new Uri("avares://Samaat.UI/Legal/LICENSE.txt")));
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        _window.Close();
        _viewModel.Dispose();
        await _runtime.DisposeAsync();
    }
}
