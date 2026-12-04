using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using MusicLayer.Presentation.Wpf.ViewModels;

namespace MusicLayer.Presentation.Wpf.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel viewModel;
    private readonly List<RadioButton> screenHistory = [];
    private int screenHistoryIndex;
    private readonly DispatcherTimer progressTimer = new(DispatcherPriority.Background)
    {
        Interval = TimeSpan.FromMilliseconds(200)
    };
    private bool userWantsNowPlayingPane = true;
    private double savedNowPlayingWidth = 336;
    private WindowState savedWindowState = WindowState.Normal;
    private bool closing;
    private bool canClose;
    private bool draggingSeekThumb;
    private bool updatingSeekSlider;
    private bool submittingSeek;
    private double seekDragStart;

    public static readonly DependencyProperty IsFullScreenProperty = DependencyProperty.Register(
        nameof(IsFullScreen), typeof(bool), typeof(MainWindow),
        new PropertyMetadata(false));

    public bool IsFullScreen
    {
        get => (bool)GetValue(IsFullScreenProperty);
        private set => SetValue(IsFullScreenProperty, value);
    }

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        TonicLogo.Source = (Icon as BitmapFrame)?.Decoder?.Frames.MaxBy(frame => frame.PixelWidth) ?? Icon;
        this.viewModel = viewModel;
        screenHistory.Add(Library);
        foreach (var screen in new[] { Library, LyricsTab, PlaylistsTab, SettingsTab })
            screen.Checked += ScreenChecked;

        viewModel.PropertyChanged += OnViewModelChanged;
        DataContext = viewModel;
        Loaded += RestorePreferences;
        Activated += OnWindowActivated;
        SizeChanged += (_, _) => UpdateResponsiveWorkspace();
        PreviewKeyDown += HandleNavigationKeys;
        SyncSeekSlider();
        progressTimer.Tick += RefreshPlaybackProgress;
        progressTimer.Start();
    }

    private async void RestorePreferences(object sender, RoutedEventArgs e)
    {
        Loaded -= RestorePreferences;
        viewModel.Lyrics.IsOpen = true;
        await viewModel.InitializeAsync();
        UpdateResponsiveWorkspace();
    }

    private void OnWindowActivated(object? sender, EventArgs e)
    {
        _ = viewModel.TrySyncFolderInBackgroundAsync();
    }

    private void UpdateResponsiveWorkspace()
    {
        if (IsFullScreen)
        {
            RailColumn.Width = new GridLength(0);
            NavigationRail.Visibility = Visibility.Collapsed;
            WorkspaceGrid.Margin = new Thickness(0);
            ApplyNowPlayingVisibility(false);
            return;
        }

        NavigationRail.Visibility = Visibility.Visible;
        WorkspaceGrid.Margin = new Thickness(8, 8, 8, 6);

        bool compactRail = ActualWidth < 920;
        RailColumn.Width = new GridLength(compactRail ? 62 : Math.Clamp(ActualWidth * 0.14, 158, 198));
        Brand.Visibility = FolderInfo.Visibility = MenuButtonLabel.Visibility = RailSectionHeading.Visibility =
            compactRail ? Visibility.Collapsed : Visibility.Visible;

        bool shortWindow = ActualHeight < 530;
        Resources["RailLinkMargin"] = new Thickness(0, shortWindow ? 0 : 2, 0, shortWindow ? 0 : 2);
        NavigationPanel.Margin = new Thickness(10, shortWindow ? 10 : 50, 10, 10);
        var routePadding = shortWindow ? 3 : 8;
        Resources["MenuRoutePadding"] = new Thickness(12, routePadding, 12, routePadding);

        VolumeLabel.Visibility = ActualWidth < 860 ? Visibility.Collapsed : Visibility.Visible;

        bool canFitSidebar = ActualWidth >= 820;
        bool screenSupportsSidebar = Library.IsChecked == true || PlaylistsTab.IsChecked == true;
        bool showSidebar = userWantsNowPlayingPane && canFitSidebar && screenSupportsSidebar;
        ApplyNowPlayingVisibility(showSidebar);
    }

    private void ApplyNowPlayingVisibility(bool visible)
    {
        if (!visible)
        {
            if (NowPlayingColumn.Width.IsAbsolute && NowPlayingColumn.Width.Value >= 240)
                savedNowPlayingWidth = NowPlayingColumn.Width.Value;
            NowPlayingScreen.Visibility = Visibility.Collapsed;
            NowPlayingSplitter.Visibility = Visibility.Collapsed;
            SplitterColumn.Width = new GridLength(0);
            NowPlayingColumn.MinWidth = 0;
            NowPlayingColumn.Width = new GridLength(0);
        }
        else
        {
            NowPlayingScreen.Visibility = Visibility.Visible;
            NowPlayingSplitter.Visibility = Visibility.Visible;
            SplitterColumn.Width = new GridLength(6);
            NowPlayingColumn.MinWidth = 268;
            double targetWidth = Math.Clamp(savedNowPlayingWidth, 280, Math.Max(280, ActualWidth * 0.34));
            NowPlayingColumn.Width = new GridLength(targetWidth);
        }

        NowPlayingPaneToggle.IsChecked = visible;
    }

    private void ToggleNowPlayingPane(object sender, RoutedEventArgs e)
    {
        if (LyricsTab.IsChecked == true || SettingsTab.IsChecked == true)
        {
            if (IsFullScreen) SetFullScreen(false);
            Library.IsChecked = true;
            userWantsNowPlayingPane = true;
        }
        else
        {
            userWantsNowPlayingPane = !userWantsNowPlayingPane;
        }
        UpdateResponsiveWorkspace();
    }

    private void ToggleNowPlayingPaneFromBar(object sender, RoutedEventArgs e)
    {
        if (LyricsTab.IsChecked == true || SettingsTab.IsChecked == true)
        {
            if (IsFullScreen) SetFullScreen(false);
            Library.IsChecked = true;
            userWantsNowPlayingPane = true;
        }
        else
        {
            userWantsNowPlayingPane = NowPlayingPaneToggle.IsChecked == true;
        }
        UpdateResponsiveWorkspace();
    }

    private void CloseNowPlayingPane(object sender, RoutedEventArgs e)
    {
        userWantsNowPlayingPane = false;
        UpdateResponsiveWorkspace();
    }

    private void OpenLibraryFavorites(object sender, RoutedEventArgs e)
    {
        viewModel.Library.Section = "Favoritas";
        Library.IsChecked = true;
    }

    private void ToggleFullScreenFromLyrics(object sender, RoutedEventArgs e) => SetFullScreen(!IsFullScreen);

    private void ToggleFullScreenFromBar(object sender, RoutedEventArgs e)
    {
        if (!IsFullScreen)
        {
            LyricsTab.IsChecked = true;
            SetFullScreen(true);
        }
        else
        {
            SetFullScreen(false);
        }
    }

    private void SetFullScreen(bool enable)
    {
        if (IsFullScreen == enable) return;
        CloseNavigationMenu(restoreFocus: false);
        IsFullScreen = enable;

        if (enable)
        {
            savedWindowState = WindowState;
            if (WindowState == WindowState.Maximized)
                WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            WindowState = savedWindowState == WindowState.Minimized ? WindowState.Normal : savedWindowState;
        }

        UpdateResponsiveWorkspace();
    }

    private async void ChooseFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Elegir carpeta de música" };
        if (dialog.ShowDialog(this) == true) await viewModel.LoadFolderAsync(dialog.FolderName);
    }

    private void HandleNavigationKeys(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F11)
        {
            if (!IsFullScreen && LyricsTab.IsChecked != true)
                LyricsTab.IsChecked = true;
            SetFullScreen(!IsFullScreen);
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            if (NavigationOverlay.IsVisible)
            {
                CloseNavigationMenu();
                e.Handled = true;
                return;
            }
            if (IsFullScreen)
            {
                SetFullScreen(false);
                e.Handled = true;
                return;
            }
        }

        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (IsFullScreen) SetFullScreen(false);
            CloseNavigationMenu(restoreFocus: false);
            Library.IsChecked = true;
            LibraryScreen.FocusSearch();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Alt && !NavigationOverlay.IsVisible && !IsFullScreen)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Left) e.Handled = GoToHistory(-1);
            if (key == Key.Right) e.Handled = GoToHistory(1);
        }
    }

    private void ScreenChecked(object sender, RoutedEventArgs e)
    {
        var screen = (RadioButton)sender;
        if (screen == LyricsTab) viewModel.Lyrics.IsOpen = true;
        else if (IsFullScreen) SetFullScreen(false);

        UpdateResponsiveWorkspace();

        if (screen == screenHistory[screenHistoryIndex]) return;
        screenHistory.RemoveRange(screenHistoryIndex + 1, screenHistory.Count - screenHistoryIndex - 1);
        screenHistory.Add(screen);
        screenHistoryIndex++;
    }

    private bool GoToHistory(int direction)
    {
        int next = screenHistoryIndex + direction;
        if (next < 0 || next >= screenHistory.Count) return false;

        screenHistoryIndex = next;
        screenHistory[next].IsChecked = true;
        return true;
    }

    private void OpenNavigationMenu(object sender, RoutedEventArgs e)
    {
        NavigationOverlay.Visibility = Visibility.Visible;
        SetScreenTabNavigation(KeyboardNavigationMode.None);
        NavigationOverlay.UpdateLayout();
        var active = SettingsTab.IsChecked == true ? MenuSettings
            : PlaylistsTab.IsChecked == true ? MenuPlaylists
            : LyricsTab.IsChecked == true ? MenuLyrics
            : MenuLibrary;
        active.Focus();
    }

    private void CloseNavigationMenu(bool restoreFocus = true)
    {
        if (NavigationOverlay.Visibility != Visibility.Visible) return;
        NavigationOverlay.Visibility = Visibility.Collapsed;
        SetScreenTabNavigation(KeyboardNavigationMode.Continue);
        if (restoreFocus) NavigationMenuButton.Focus();
    }

    private void SetScreenTabNavigation(KeyboardNavigationMode mode)
    {
        KeyboardNavigation.SetTabNavigation(NavigationRail, mode);
        KeyboardNavigation.SetTabNavigation(ScreenHost, mode);
        KeyboardNavigation.SetTabNavigation(PlayerBar, mode);
    }

    private void DismissNavigationMenu(object sender, RoutedEventArgs e) => CloseNavigationMenu();
    private void DismissNavigationBackdrop(object sender, MouseButtonEventArgs e) => CloseNavigationMenu();

    private void NavigateFromMenu(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { CommandParameter: RadioButton destination }) return;
        destination.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
        CloseNavigationMenu();
    }

    private void ImportFromMenu(object sender, RoutedEventArgs e)
    {
        CloseNavigationMenu();
        ChooseFolder(sender, e);
    }

    private void ShowLyrics(object sender, RoutedEventArgs e)
    {
        CloseNavigationMenu(restoreFocus: false);
        if (LyricsTab.IsChecked == true)
        {
            if (IsFullScreen) SetFullScreen(false);
            if (!GoToHistory(-1)) Library.IsChecked = true;
        }
        else
        {
            LyricsTab.IsChecked = true;
        }
    }

    private void ChooseAnotherSong(object sender, RoutedEventArgs e)
    {
        if (IsFullScreen) SetFullScreen(false);
        Library.IsChecked = true;
        LibraryScreen.FocusSongList();
    }

    private async void RetryPlayback(object sender, RoutedEventArgs e)
        => await viewModel.RetryPlaybackAsync();

    private async void PlayPrevious(object sender, RoutedEventArgs e)
        => await viewModel.PlayPreviousAsync();

    private async void PlayNext(object sender, RoutedEventArgs e)
        => await viewModel.PlayNextAsync();

    private async void TogglePlayback(object sender, RoutedEventArgs e)
        => await viewModel.TogglePlaybackAsync();

    private void CycleRepeatMode(object sender, RoutedEventArgs e)
        => viewModel.CycleRepeat();

    private void ToggleMute(object sender, RoutedEventArgs e)
        => viewModel.ToggleMute();

    private async void RefreshPlaybackProgress(object? sender, EventArgs e)
        => await viewModel.RefreshPlaybackProgressAsync();

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.ProgressFraction)) SyncSeekSlider();
    }

    private void SyncSeekSlider()
    {
        if (draggingSeekThumb || submittingSeek) return;
        updatingSeekSlider = true;
        try { SeekSlider.Value = viewModel.ProgressFraction; }
        finally { updatingSeekSlider = false; }
    }

    private async void SeekSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!updatingSeekSlider && !draggingSeekThumb && SeekSlider.IsEnabled)
            await CommitSeekAsync(e.NewValue);
    }

    private void SeekSliderEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is true)
        {
            if (IsLoaded) SyncSeekSlider();
            return;
        }

        if (!draggingSeekThumb) return;
        draggingSeekThumb = false;
        var slider = (Slider)sender;
        if (slider.Template?.FindName("PART_Track", slider) is Track track)
            track.Thumb?.CancelDrag();
    }

    private void SeekDragStarted(object sender, DragStartedEventArgs e)
    {
        draggingSeekThumb = SeekSlider.IsEnabled && !submittingSeek;
        seekDragStart = SeekSlider.Value;
    }

    private async void SeekDragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (!draggingSeekThumb) return;
        draggingSeekThumb = false;
        if (e.Canceled || SeekSlider.Value == seekDragStart) SyncSeekSlider();
        else await CommitSeekAsync(SeekSlider.Value);
    }

    private async Task CommitSeekAsync(double fraction)
    {
        if (submittingSeek) return;
        submittingSeek = true;
        try { await viewModel.SeekAsync(fraction); }
        finally
        {
            submittingSeek = false;
            SyncSeekSlider();
        }
    }

    protected override async void OnClosing(CancelEventArgs e)
    {
        if (canClose) { base.OnClosing(e); return; }
        e.Cancel = true;
        base.OnClosing(e);
        if (closing) return;
        closing = true;
        progressTimer.Stop();
        progressTimer.Tick -= RefreshPlaybackProgress;
        Activated -= OnWindowActivated;
        viewModel.PropertyChanged -= OnViewModelChanged;
        try
        {
            try { await viewModel.DisposeAsync(); }
            finally { await ((App)System.Windows.Application.Current).ReleaseServicesAsync(); }
        }
        catch (Exception error)
        {
            MessageBox.Show(this, $"Error al liberar recursos: {error.Message}", Title, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            await Dispatcher.Yield();
            canClose = true;
            Close();
        }
    }
}
