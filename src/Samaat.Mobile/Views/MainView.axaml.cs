using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Platform;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Samaat.Mobile.ViewModels;
using Samaat.UI.Controls;

namespace Samaat.Mobile.Views;

public partial class MainView : UserControl
{
    // Matches Border.navBar in Mobile.axaml; the bottom grows by the gesture bar's height.
    private static readonly Thickness NavBarPadding = new(8, 4);

    // Border.bottomSheet's, in the same way.
    private static readonly Thickness SheetPadding = new(20, 20, 20, 24);

    private TopLevel? _topLevel;
    private IInsetsManager? _insets;

    private readonly Dictionary<string, double> _scrolled = [];
    private MainViewModel? _viewModel;
    private string _page = "";

    public MainView()
    {
        InitializeComponent();
        DeviceStage.Anchor = DevicePage.StandsHere;
        DataContextChanged += (_, _) => Attach();
        AddHandler(Button.ClickEvent, OnClick);
        LinkSheetLayer.PropertyChanged += OnLinkSheet;
    }

    // The keyboard's and the screen reader's place goes into the sheet, and back to the key that opened it.
    private void OnLinkSheet(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != IsVisibleProperty)
        {
            return;
        }

        if (LinkSheetLayer.IsVisible)
        {
            Dispatcher.UIThread.Post(() => LinkSheetBox.GetVisualDescendants().OfType<Button>().LastOrDefault(b => b.IsEffectivelyVisible && b.IsEffectivelyEnabled)?.Focus(), DispatcherPriority.Input);
        }
        else
        {
            Dispatcher.UIThread.Post(() => DevicePage.LinkKey.Focus(), DispatcherPriority.Input);
        }
    }

    private void OnBesideSheet(object? sender, PointerPressedEventArgs e)
    {
        _viewModel?.SelectedDevice?.CloseLinkSheet();
        e.Handled = true;
    }

    // A tapped card grows into the page it opens. This runs before the button's command changes the page.
    private void OnClick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is Button { DataContext: DeviceItemViewModel } button && button.Classes.Contains("deviceRow") && _topLevel is { } root
            && button.FindAncestorOfType<Border>(false, b => b.Classes.Contains("deviceCard")) is { } card && card.TranslatePoint(default, root) is { } at)
        {
            var grows = Reveal.Start(root, new Rect(at, card.Bounds.Size), card.CornerRadius.TopLeft, TimeSpan.FromMilliseconds(360), () => _viewModel?.ShowDevice == true);
            Classes.Set("growing", grows);
        }
        else
        {
            Classes.Set("growing", false);
        }
    }

    private void Attach()
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
        }

        _viewModel = DataContext as MainViewModel;
        _page = PageOf(_viewModel);
        _scrolled.Clear();
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += OnViewModelChanged;
        }
    }

    private static string PageOf(MainViewModel? viewModel) => viewModel switch
    {
        null => "",
        { ShowHelp: true } => "help",
        { ShowDiagnostics: true } => "diagnostics",
        { ShowDevice: true } => "device",
        _ => viewModel.Tab.ToString(),
    };

    // One scroll viewer holds every page. A page opens at its top; going back returns to where you had scrolled.
    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        var page = PageOf(_viewModel);
        if (page == _page)
        {
            return;
        }

        _scrolled[_page] = Scroller.Offset.Y;
        _page = page;
        var y = _viewModel!.IsGoingBack ? _scrolled.GetValueOrDefault(page) : 0;
        Scroller.Offset = default;

        // The page's movement starts once the page exists: building it can take longer than the movement lasts.
        Classes.Set("arriving", true);
        Dispatcher.UIThread.Post(() => Classes.Set("arriving", false), DispatcherPriority.Background);
        if (y > 0)
        {
            // After layout: the page isn't as tall as it was until it has been measured again.
            Dispatcher.UIThread.Post(() => Scroller.Offset = new Vector(0, y), DispatcherPriority.Loaded);
        }
    }

    // Android's back gesture goes back from a device page or tab before it leaves the app.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _topLevel = TopLevel.GetTopLevel(this);
        if (_topLevel is not null)
        {
            _topLevel.BackRequested += OnBackRequested;
            if (DataContext is MainViewModel viewModel)
            {
                viewModel.CopyToClipboard = CopyAsync;
                viewModel.PickPicture = PickPictureAsync;
            }


            // Android 15+ draws apps edge to edge: the ink background runs under the system bars and the content keeps
            // clear of them, the navigation bar's surface reaching down under the gesture bar.
            _insets = _topLevel.InsetsManager;
            if (_insets is not null)
            {
                _insets.DisplayEdgeToEdgePreference = true;
                _insets.SafeAreaChanged += OnSafeAreaChanged;
                ApplySafeArea(_insets.SafeAreaPadding);
            }
        }
    }

    private Task CopyAsync(string text) =>
        _topLevel?.Clipboard is { } clipboard
            ? clipboard.SetTextAsync(text)
            : Task.FromException(new InvalidOperationException("This phone gave no clipboard to copy to."));

    private async Task<Stream?> PickPictureAsync()
    {
        if (_topLevel is null)
        {
            return null;
        }

        // Every picture, not only those Samaat can read: a greyed-out photo gives no reason, a message does.
        var files = await _topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a picture of your earbuds",
            FileTypeFilter = [FilePickerFileTypes.ImageAll],
        });
        return files.Count == 0 ? null : await files[0].OpenReadAsync();
    }

    private void OnSafeAreaChanged(object? sender, SafeAreaChangedArgs e) => ApplySafeArea(e.SafeAreaPadding);

    /// <summary>Done here, not by Avalonia (AutoSafeAreaPadding is off in the XAML), or the notch would be kept clear of twice.</summary>
    internal void ApplySafeArea(Thickness safe)
    {
        Root.Margin = new Thickness(safe.Left, safe.Top, safe.Right, 0);
        DeviceStage.Margin = new Thickness(-safe.Left, -safe.Top, -safe.Right, 0); // the light runs under the status bar
        LinkSheetBox.Padding = new Thickness(SheetPadding.Left + safe.Left, SheetPadding.Top, SheetPadding.Right + safe.Right, SheetPadding.Bottom + safe.Bottom);
        NavBar.Padding = new Thickness(NavBarPadding.Left, NavBarPadding.Top, NavBarPadding.Right, NavBarPadding.Bottom + safe.Bottom);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_insets is not null)
        {
            _insets.SafeAreaChanged -= OnSafeAreaChanged;
            _insets = null;
        }

        if (_topLevel is not null)
        {
            _topLevel.BackRequested -= OnBackRequested;
            _topLevel = null;
        }

        base.OnDetachedFromVisualTree(e);
    }

    private void OnBackRequested(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MainViewModel viewModel && viewModel.GoBack())
        {
            e.Handled = true;
        }
    }
}
