using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MusicLayer.Application.UseCases.Lyrics;
using MusicLayer.Presentation.Wpf.ViewModels;
using MusicLayer.Shared.ViewModels;

namespace MusicLayer.Presentation.Wpf.Views;

public partial class LyricsView : UserControl
{
    private const int MinimumTextScale = 80;
    private const int MaximumTextScale = 160;
    private const int TextScaleStep = 10;
    private int textScale = 100;
    private LyricsViewModel? model;
    private MainViewModel? windowModel;
    private DispatcherOperation? pendingFollow;
    private readonly DispatcherTimer scrollTimer = new(DispatcherPriority.Render)
    {
        Interval = TimeSpan.FromMilliseconds(16)
    };
    private readonly DispatcherTimer manualScrollTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private ScrollViewer? scrolling;
    private double startOffset;
    private double targetOffset;
    private long scrollStarted;

    public event RoutedEventHandler? FullScreenToggleRequested;

    public static readonly DependencyProperty IsFullScreenProperty = DependencyProperty.Register(
        nameof(IsFullScreen), typeof(bool), typeof(LyricsView),
        new PropertyMetadata(false, (view, _) => ((LyricsView)view).UpdateLayoutForSize()));

    public bool IsFullScreen
    {
        get => (bool)GetValue(IsFullScreenProperty);
        set => SetValue(IsFullScreenProperty, value);
    }

    public static readonly DependencyProperty FollowLyricsProperty = DependencyProperty.Register(
        nameof(FollowLyrics), typeof(bool), typeof(LyricsView),
        new PropertyMetadata(true, (view, _) => ((LyricsView)view).FollowActive()));

    public bool FollowLyrics
    {
        get => (bool)GetValue(FollowLyricsProperty);
        set => SetValue(FollowLyricsProperty, value);
    }

    public static readonly DependencyProperty AmbientCoverProperty = DependencyProperty.Register(
        nameof(AmbientCover), typeof(BitmapSource), typeof(LyricsView),
        new PropertyMetadata(null, (view, change) => ((LyricsView)view).UpdateAmbient((BitmapSource?)change.NewValue)));

    public BitmapSource? AmbientCover
    {
        get => (BitmapSource?)GetValue(AmbientCoverProperty);
        set => SetValue(AmbientCoverProperty, value);
    }

    public LyricsView()
    {
        InitializeComponent();
        ApplyTextSizes(0, compact: true);
        scrollTimer.Tick += AnimateScroll;
        manualScrollTimer.Tick += ResumeAfterScrolling;
        IsVisibleChanged += (_, _) =>
        {
            SyncPresentationState();
            FollowActive();
        };
    }

    private void RequestFullScreenToggle(object sender, RoutedEventArgs e)
        => FullScreenToggleRequested?.Invoke(this, e);

    private void UpdateAmbient(BitmapSource? cover)
    {
        var tint = cover is null ? Color.FromRgb(37, 232, 164) : SampleCover(cover);
        TransitionTo(AmbientGlow, Color.FromRgb(
            (byte)(8 + .15 * tint.R), (byte)(20 + .15 * tint.G), (byte)(26 + .15 * tint.B)));
        TransitionTo(AmbientShade, Color.FromRgb(
            (byte)(6 + .07 * tint.R), (byte)(16 + .07 * tint.G), (byte)(22 + .07 * tint.B)));
    }

    private static Color SampleCover(BitmapSource cover)
    {
        var sample = new TransformedBitmap(cover, new ScaleTransform(16d / cover.PixelWidth, 16d / cover.PixelHeight));
        var bitmap = new FormatConvertedBitmap(sample, PixelFormats.Bgra32, null, 0);
        var stride = bitmap.PixelWidth * 4;
        var pixels = new byte[stride * bitmap.PixelHeight];
        bitmap.CopyPixels(pixels, stride, 0);

        double red = 0, green = 0, blue = 0, total = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var b = pixels[i];
            var g = pixels[i + 1];
            var r = pixels[i + 2];
            var chroma = Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
            var weight = pixels[i + 3] * (chroma + 24d);
            red += r * weight;
            green += g * weight;
            blue += b * weight;
            total += weight;
        }

        return total == 0 ? Colors.Transparent :
            Color.FromRgb((byte)(red / total), (byte)(green / total), (byte)(blue / total));
    }

    private void TransitionTo(GradientStop stop, Color target)
    {
        if (Equals(stop.GetAnimationBaseValue(GradientStop.ColorProperty), target)) return;
        var from = stop.Color;
        stop.Color = target;
        var animation = IsVisible && SystemParameters.ClientAreaAnimation
            ? new ColorAnimation(from, target, TimeSpan.FromMilliseconds(650)) { FillBehavior = FillBehavior.Stop }
            : null;
        stop.BeginAnimation(GradientStop.ColorProperty, animation);
    }

    private void ResizeComposition(object sender, SizeChangedEventArgs e) => UpdateLayoutForSize();

    private void UpdateLayoutForSize()
    {
        var width = Layout.ActualWidth;
        var height = Layout.ActualHeight;
        if (width <= 0 || height <= 0) return;

        var compact = width < 680 || height < 360;
        var gutter = compact ? 14 : Math.Clamp(width * (IsFullScreen ? .055 : .035), 22, 72);
        var maxCover = IsFullScreen ? 410 : 320;
        var cover = compact ? 52 : Math.Min(Math.Min(width * .26, height * .52), maxCover);

        DockPanel.SetDock(TrackPanel, compact ? Dock.Top : Dock.Left);
        TrackPanel.Orientation = compact ? Orientation.Horizontal : Orientation.Vertical;
        NowPlayingBadgeRow.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        QualityRow.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ScaleControls.Visibility = width < 560 ? Visibility.Collapsed : Visibility.Visible;

        TrackPanel.Margin = compact
            ? new Thickness(gutter, 6, gutter, 4)
            : new Thickness(gutter, 0, gutter * 0.85, 0);
        Artwork.Width = Artwork.Height = cover;
        Artwork.CornerRadius = new CornerRadius(compact ? 10 : 18);
        TrackInfo.Margin = compact ? new Thickness(12, 0, 0, 0) : new Thickness(0, 16, 0, 0);
        TrackInfo.Width = compact ? Math.Max(0, width - 2 * gutter - cover - 14) : cover;
        VersePanel.Margin = new Thickness(compact ? gutter : 8, compact ? 6 : 12, gutter, compact ? 6 : 16);

        ApplyTextSizes(width, compact);
        FollowActive();
    }

    private void DecreaseTextSize(object sender, RoutedEventArgs e) => ChangeTextScale(-TextScaleStep);
    private void IncreaseTextSize(object sender, RoutedEventArgs e) => ChangeTextScale(TextScaleStep);

    private void ChangeTextScale(int change)
    {
        textScale = Math.Clamp(textScale + change, MinimumTextScale, MaximumTextScale);
        var width = Layout.ActualWidth;
        ApplyTextSizes(width, width < 680 || Layout.ActualHeight < 360);
        FollowActive();
    }

    private void ApplyTextSizes(double width, bool compact)
    {
        var scale = (textScale / 100d) * (IsFullScreen ? 1.12 : 1.0);
        Resources["VerseSize"] = (compact ? 19d : Math.Clamp(width * .026, 22, 36)) * scale;
        Resources["ActiveVerseSize"] = (compact ? 23d : Math.Clamp(width * .035, 28, 48)) * scale;
        Resources["PlainVerseSize"] = 21d * scale;
        Resources["PlainVerseLineHeight"] = 32d * scale;
        LyricsScaleLabel.Text = $"{textScale} %";
        SmallerLyrics.IsEnabled = textScale > MinimumTextScale;
        LargerLyrics.IsEnabled = textScale < MaximumTextScale;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        AttachWindowModel(Window.GetWindow(this)?.DataContext as MainViewModel);
        Attach(DataContext as LyricsViewModel);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        AttachWindowModel(null);
        Attach(null);
    }

    private void ContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsLoaded) Attach(e.NewValue as LyricsViewModel);
    }

    private void AttachWindowModel(MainViewModel? main)
    {
        if (ReferenceEquals(windowModel, main)) return;
        if (windowModel is not null) windowModel.PropertyChanged -= OnWindowModelChanged;
        windowModel = main;
        if (windowModel is not null) windowModel.PropertyChanged += OnWindowModelChanged;
    }

    private void OnWindowModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.RealtimeLyrics))
        {
            SyncPresentationState();
            FollowActive();
        }
    }

    private void Attach(LyricsViewModel? value)
    {
        if (model is not null) model.PropertyChanged -= OnLyricsChanged;
        model = value;
        if (model is not null) model.PropertyChanged += OnLyricsChanged;
        ResetFollowing();
        SyncPresentationState();
        FollowActive();
    }

    private void OnLyricsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LyricsViewModel.Rows))
        {
            ResetFollowing();
            PlainScroll.ScrollToTop();
            FindScrollViewer(LinesList)?.ScrollToTop();
        }
        if (e.PropertyName is nameof(LyricsViewModel.Rows)
            or nameof(LyricsViewModel.PlainText)
            or nameof(LyricsViewModel.Status)
            or nameof(LyricsViewModel.DocumentKind)
            or nameof(LyricsViewModel.UsesLocalFile))
        {
            SyncPresentationState();
        }
        if (e.PropertyName == nameof(LyricsViewModel.ActiveLineIndex))
        {
            UpdateResumeButtonVisibility();
            FollowActive();
        }
    }

    private void SyncPresentationState()
    {
        if (model is not { } lyrics) return;

        bool realtime = windowModel?.RealtimeLyrics ?? true;
        var kind = lyrics.DocumentKind;

        SyncBadgeText.Text = kind switch
        {
            LyricsDocumentKind.Synchronized => realtime ? "SÍNCRONAS" : "LECTURA",
            LyricsDocumentKind.Plain => "SIN TIEMPOS",
            LyricsDocumentKind.Instrumental => "INSTRUMENTAL",
            null => "BUSCANDO",
            _ => "SIN LETRA"
        };

        SourcePillLabel.Text = lyrics.UsesLocalFile ? "LRC LOCAL" : "LRCLIB • LRC";

        bool showPlain = kind == LyricsDocumentKind.Plain || (kind == LyricsDocumentKind.Synchronized && !realtime);
        PlainScroll.Visibility = showPlain ? Visibility.Visible : Visibility.Collapsed;
        if (showPlain)
        {
            PlainBodyText.Text = kind == LyricsDocumentKind.Synchronized && !realtime
                ? string.Join("\n", lyrics.Rows.Where(r => !string.IsNullOrWhiteSpace(r.Text)).Select(r => r.Text))
                : (lyrics.PlainText ?? "");
        }

        UpdateResumeButtonVisibility();
    }

    private void UpdateResumeButtonVisibility()
    {
        bool show = manualScrollTimer.IsEnabled
            && FollowLyrics
            && (windowModel?.RealtimeLyrics ?? true)
            && model is { DocumentKind: LyricsDocumentKind.Synchronized, ActiveLineIndex: >= 0 };
        ResumeFollowButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ResumeFollowingNow(object sender, RoutedEventArgs e)
    {
        manualScrollTimer.Stop();
        UpdateResumeButtonVisibility();
        FollowActive();
    }

    private void OpenLrcMenu(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        var importItem = new MenuItem { Header = "Añadir o reemplazar archivo .lrc…" };
        importItem.Click += AddLocalLrc;
        menu.Items.Add(importItem);

        bool realtime = windowModel?.RealtimeLyrics ?? true;
        var modeItem = new MenuItem
        {
            Header = realtime ? "Cambiar a lectura continua" : "Activar letras sincronizadas en vivo"
        };
        modeItem.Click += (_, _) =>
        {
            if (windowModel is not null)
                windowModel.RealtimeLyrics = !windowModel.RealtimeLyrics;
        };
        menu.Items.Add(modeItem);

        if (model?.CanRetry == true)
        {
            menu.Items.Add(new Separator());
            var retryItem = new MenuItem { Header = "Volver a consultar LRCLIB" };
            retryItem.Click += RetryLyrics;
            menu.Items.Add(retryItem);
        }

        menu.PlacementTarget = LrcOptionsBtn;
        menu.IsOpen = true;
    }

    private async void AddLocalLrc(object sender, RoutedEventArgs e)
    {
        var main = windowModel ?? Window.GetWindow(this)?.DataContext as MainViewModel;
        if (main?.CoverSong is not { } song || model is null) return;
        await NowPlayingView.ImportLrcFileAsync(Window.GetWindow(this), song.FilePath, model);
        SyncPresentationState();
    }

    private void FollowActive()
    {
        StopFollowingMotion();
        if (!IsLoaded || !IsVisible || !FollowLyrics || !(windowModel?.RealtimeLyrics ?? true) ||
            manualScrollTimer.IsEnabled || model is not { ActiveLineIndex: >= 0 } lyrics)
            return;

        var row = lyrics.Rows[lyrics.ActiveLineIndex];
        pendingFollow = Dispatcher.InvokeAsync(() => PositionVerse(row), DispatcherPriority.Loaded);
    }

    private void PositionVerse(LyricRow row)
    {
        pendingFollow = null;
        if (FindScrollViewer(LinesList) is not { ViewportHeight: > 0 } scroll) return;
        if (LinesList.ItemContainerGenerator.ContainerFromItem(row) is not FrameworkElement)
        {
            LinesList.ScrollIntoView(row);
            LinesList.UpdateLayout();
        }
        if (LinesList.ItemContainerGenerator.ContainerFromItem(row) is not FrameworkElement verse) return;

        var viewport = scroll.ViewportHeight;
        var readingPosition = Math.Clamp(viewport - verse.ActualHeight, 0, viewport * .36);
        var top = verse.TranslatePoint(new Point(), scroll).Y;
        startOffset = scroll.VerticalOffset;
        targetOffset = Math.Clamp(startOffset + top - readingPosition, 0, scroll.ScrollableHeight);
        if (!SystemParameters.ClientAreaAnimation || Math.Abs(targetOffset - startOffset) < 2)
        {
            scroll.ScrollToVerticalOffset(targetOffset);
            return;
        }

        scrolling = scroll;
        scrollStarted = Stopwatch.GetTimestamp();
        scrollTimer.Start();
    }

    private void AnimateScroll(object? sender, EventArgs e)
    {
        var progress = Math.Min(1, Stopwatch.GetElapsedTime(scrollStarted).TotalMilliseconds / 350);
        var eased = 1 - Math.Pow(1 - progress, 3);
        scrolling?.ScrollToVerticalOffset(startOffset + (targetOffset - startOffset) * eased);
        if (progress >= 1) StopFollowingMotion();
    }

    private void StopFollowingMotion()
    {
        pendingFollow?.Abort();
        pendingFollow = null;
        scrollTimer.Stop();
        scrolling = null;
    }

    private static ScrollViewer? FindScrollViewer(DependencyObject parent)
    {
        if (parent is ScrollViewer scroll) return scroll;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            if (FindScrollViewer(VisualTreeHelper.GetChild(parent, i)) is { } child) return child;
        }
        return null;
    }

    private void ResetFollowing()
    {
        StopFollowingMotion();
        manualScrollTimer.Stop();
        UpdateResumeButtonVisibility();
    }

    private void ResumeAfterScrolling(object? sender, EventArgs e)
    {
        if (Mouse.Captured is DependencyObject captured && LinesList.IsAncestorOf(captured)) return;
        manualScrollTimer.Stop();
        UpdateResumeButtonVisibility();
        FollowActive();
    }

    private async void SeekToVerse(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LyricRow row } && model is not null)
        {
            manualScrollTimer.Stop();
            UpdateResumeButtonVisibility();
            await model.SeekToLineAsync(row);
            FollowActive();
        }
    }

    private async void RetryLyrics(object sender, RoutedEventArgs e)
    {
        if (model is { } lyrics) await lyrics.RetryAsync();
    }

    private void PauseFollowing()
    {
        StopFollowingMotion();
        manualScrollTimer.Stop();
        manualScrollTimer.Start();
        UpdateResumeButtonVisibility();
    }

    private void ManualWheel(object sender, MouseWheelEventArgs e) => PauseFollowing();
    private void ManualTouch(object sender, TouchEventArgs e) => PauseFollowing();

    private void ManualKey(object sender, KeyEventArgs e)
    {
        if (FindScrollViewer(LinesList) is not { } scroll) return;
        switch (e.Key)
        {
            case Key.Up: scroll.LineUp(); break;
            case Key.Down: scroll.LineDown(); break;
            case Key.PageUp: scroll.PageUp(); break;
            case Key.PageDown: scroll.PageDown(); break;
            case Key.Home: scroll.ScrollToTop(); break;
            case Key.End: scroll.ScrollToBottom(); break;
            default: return;
        }
        PauseFollowing();
        e.Handled = true;
    }

    private void ManualClick(object sender, MouseButtonEventArgs e)
    {
        for (var target = e.OriginalSource as Visual; target is not null; target = VisualTreeHelper.GetParent(target) as Visual)
        {
            if (target is System.Windows.Controls.Primitives.ScrollBar) { PauseFollowing(); break; }
            if (target == LinesList) break;
        }
    }
}
