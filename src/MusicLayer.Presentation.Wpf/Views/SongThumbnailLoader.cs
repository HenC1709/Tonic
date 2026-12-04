using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using MusicLayer.Presentation.Wpf.ViewModels;
using MusicLayer.Shared.ViewModels;

namespace MusicLayer.Presentation.Wpf.Views;

/// <summary>
/// Super-scroll thumbnail loader ported from MAUI's LibraryTrackListHandler:
/// - Suppresses/clears row artwork for ~190 ms during fast mouse-wheel bursts OR scrollbar drags
///   so virtualized row recycling stays smooth at 60/120 FPS.
/// - Restores thumbnails immediately once scrolling settles, using CoverArtCache (LRU + persistent JPEG cache)
///   with a subtle 115 ms fade-in.
/// </summary>
internal sealed class SongThumbnailLoader
{
    private static readonly TimeSpan SettleDelay = TimeSpan.FromMilliseconds(190);
    private static readonly Duration FadeDuration = new(TimeSpan.FromMilliseconds(115));

    private readonly DispatcherTimer settleTimer;
    private readonly HashSet<Image> trackedImages = [];
    private TaskCompletionSource? scrollSettled;
    private long lastScrollTick;
    private long lastWheelTick;
    private int wheelBurstCount;
    private double rollingVerticalDelta;
    private bool fastScrolling;
    private MainViewModel? lastModel;
    private ImageSource? lastFallback;

    public SongThumbnailLoader()
    {
        settleTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = SettleDelay
        };
        settleTimer.Tick += OnScrollSettled;
    }

    public bool IsFastScrolling => fastScrolling;

    public void AttachScrollHost(DependencyObject listControl)
    {
        if (listControl is UIElement element)
        {
            element.AddHandler(UIElement.PreviewMouseWheelEvent, new MouseWheelEventHandler(OnPreviewMouseWheel), handledEventsToo: true);
            element.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrollChanged));
        }
    }

    private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta == 0) return;

        long now = Environment.TickCount64;
        if (now - lastWheelTick <= 240)
            wheelBurstCount++;
        else
            wheelBurstCount = 1;
        lastWheelTick = now;

        // Trigger super-scroll cover suppression on rapid wheel spinning (2+ ticks within 240ms)
        // or high-velocity free-spin wheel impulses.
        if (fastScrolling || wheelBurstCount >= 2 || Math.Abs(e.Delta) >= 240)
            EnterFastScroll();
    }

    private void OnScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (Math.Abs(e.VerticalChange) < 0.5 || e.ViewportHeightChange != 0) return;

        long now = Environment.TickCount64;
        if (now - lastScrollTick <= 220)
            rollingVerticalDelta += Math.Abs(e.VerticalChange);
        else
            rollingVerticalDelta = Math.Abs(e.VerticalChange);
        lastScrollTick = now;

        // Trigger on scrollbar thumb drags, page jumps, or sustained fast wheel/trackpad scrolling.
        bool isRapid = fastScrolling
            || Math.Abs(e.VerticalChange) >= 56
            || rollingVerticalDelta >= 72;

        if (isRapid)
            EnterFastScroll();
    }

    private void EnterFastScroll()
    {
        if (!fastScrolling)
        {
            fastScrolling = true;
            scrollSettled ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            StripVisibleCovers();
        }

        settleTimer.Stop();
        settleTimer.Start();
    }

    private void StripVisibleCovers()
    {
        foreach (var img in trackedImages)
        {
            if (img.IsLoaded)
            {
                CancelPending(img);
                img.BeginAnimation(UIElement.OpacityProperty, null);
                img.Opacity = 0;
                img.Source = null;
            }
        }
    }

    private void OnScrollSettled(object? sender, EventArgs e)
    {
        settleTimer.Stop();
        fastScrolling = false;
        wheelBurstCount = 0;
        rollingVerticalDelta = 0;

        var pending = scrollSettled;
        scrollSettled = null;
        pending?.TrySetResult();

        if (lastFallback is null) return;
        foreach (var img in trackedImages.ToArray())
        {
            if (img.IsLoaded && img.Source is null)
                Refresh(img, lastModel, lastFallback, animateIn: true);
        }
    }

    public void Unregister(Image image)
    {
        trackedImages.Remove(image);
        Reset(image);
    }

    public static void Reset(Image image)
    {
        CancelPending(image);
        image.BeginAnimation(UIElement.OpacityProperty, null);
        image.Opacity = 1;
        image.Source = null;
    }

    private static void CancelPending(Image image)
    {
        (image.Tag as CancellationTokenSource)?.Cancel();
        (image.Tag as CancellationTokenSource)?.Dispose();
        image.Tag = null;
    }

    public async void Refresh(Image image, MainViewModel? model, ImageSource fallback, bool animateIn = false)
    {
        trackedImages.Add(image);
        lastModel = model;
        lastFallback = fallback;

        CancelPending(image);
        if (image.DataContext is not SongRow row || model is null)
        {
            image.Source = null;
            return;
        }

        // During active super-scroll (mouse wheel or scrollbar), strip covers until motion settles.
        if (fastScrolling)
        {
            image.BeginAnimation(UIElement.OpacityProperty, null);
            image.Opacity = 0;
            image.Source = null;
            return;
        }

        // Instant synchronous hit from RAM LRU cache (zero flicker, zero async allocation).
        if (CoverArtCache.TryFind(row.Song.FilePath, out var instant))
        {
            ApplySource(image, instant ?? fallback, animateIn);
            return;
        }

        image.Source = null;
        image.Opacity = 0;

        var request = new CancellationTokenSource();
        image.Tag = request;
        var token = request.Token;
        try
        {
            if (scrollSettled?.Task is { } waitTask)
                await waitTask.WaitAsync(token);

            if (token.IsCancellationRequested) return;

            var art = await CoverArtCache.GetOrLoadAsync(row.Song, model, token);
            if (token.IsCancellationRequested || image.Tag != request) return;

            ApplySource(image, art ?? fallback, animateIn: true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception)
        {
            if (!token.IsCancellationRequested && image.Tag == request)
                ApplySource(image, fallback, animateIn: false);
        }
        finally
        {
            if (image.Tag == request)
            {
                image.Tag = null;
                request.Dispose();
            }
        }
    }

    private static void ApplySource(Image image, ImageSource source, bool animateIn)
    {
        image.Source = source;
        if (animateIn && SystemParameters.ClientAreaAnimation)
        {
            image.Opacity = 0.15;
            image.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.15, 1.0, FadeDuration));
        }
        else
        {
            image.BeginAnimation(UIElement.OpacityProperty, null);
            image.Opacity = 1.0;
        }
    }
}
