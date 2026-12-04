using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace MusicLayer.Presentation.Wpf.Views;

/// <summary>
/// 3-bar animated emerald equalizer badge ported from MAUI's LibrarySongRowView.DrawEqualizer.
/// Animates smoothly when IsPlaying is true and settles gracefully when paused.
/// </summary>
public sealed class EqualizerBadge : FrameworkElement
{
    private static readonly Brush BarBrush = CreateMintBrush();
    private readonly DispatcherTimer timer = new(DispatcherPriority.Render)
    {
        Interval = TimeSpan.FromMilliseconds(33)
    };
    private double energy;
    private long lastTicks;

    public static readonly DependencyProperty IsPlayingProperty = DependencyProperty.Register(
        nameof(IsPlaying), typeof(bool), typeof(EqualizerBadge),
        new PropertyMetadata(false, (d, _) => ((EqualizerBadge)d).UpdateAnimationState()));

    public bool IsPlaying
    {
        get => (bool)GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }

    public EqualizerBadge()
    {
        Width = 16;
        Height = 15;
        IsHitTestVisible = false;
        timer.Tick += OnFrame;
        IsVisibleChanged += (_, _) => UpdateAnimationState();
        Unloaded += (_, _) => timer.Stop();
    }

    private void UpdateAnimationState()
    {
        if (!IsVisible)
        {
            timer.Stop();
            return;
        }

        lastTicks = Stopwatch.GetTimestamp();
        if (IsPlaying || energy > 0.01)
        {
            if (!timer.IsEnabled) timer.Start();
        }
        InvalidateVisual();
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        if (!IsVisible)
        {
            timer.Stop();
            return;
        }

        long now = Stopwatch.GetTimestamp();
        double dt = lastTicks == 0 ? 0.033 : Math.Clamp(Stopwatch.GetElapsedTime(lastTicks, now).TotalSeconds, 0.008, 0.08);
        lastTicks = now;

        double target = IsPlaying ? 1.0 : 0.0;
        energy += (target - energy) * Math.Min(1.0, dt * 7.5);
        if (Math.Abs(target - energy) < 0.01)
        {
            energy = target;
            if (!IsPlaying) timer.Stop();
        }

        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth > 0 ? ActualWidth : 16;
        double h = ActualHeight > 0 ? ActualHeight : 14;
        double barWidth = 2.8;
        double gap = 2.2;
        double maxHeight = Math.Min(14.0, h);
        double bottom = (h + maxHeight) * 0.5;
        double startX = (w - (barWidth * 3 + gap * 2)) * 0.5;
        double radius = barWidth * 0.5;
        double phase = Environment.TickCount64 / 185.0;

        for (int i = 0; i < 3; i++)
        {
            double rest = i switch { 0 => 0.42, 1 => 0.70, _ => 0.34 };
            double live = 0.28 + 0.72 * (0.5 + 0.5 * Math.Sin(phase + i * 1.75));
            double level = rest + (live - rest) * energy;
            double barH = Math.Max(barWidth, maxHeight * level);
            double left = startX + i * (barWidth + gap);
            dc.DrawRoundedRectangle(BarBrush, null, new Rect(left, bottom - barH, barWidth, barH), radius, radius);
        }
    }

    private static SolidColorBrush CreateMintBrush()
    {
        var b = new SolidColorBrush(Color.FromRgb(0x25, 0xE8, 0xA4));
        b.Freeze();
        return b;
    }
}

/// <summary>
/// 34-bar live emerald spectrum visualizer ported from MAUI's AudioSpectrumViewHandler.
/// </summary>
public sealed class AudioSpectrumBar : FrameworkElement
{
    private const int BarCount = 34;
    private static readonly double[] Envelope = BuildEnvelope();
    private static readonly Brush SpectrumBrush = CreateSpectrumBrush();

    private readonly double[] smoothed = new double[BarCount];
    private readonly DispatcherTimer timer = new(DispatcherPriority.Render)
    {
        Interval = TimeSpan.FromMilliseconds(33)
    };
    private double energy;
    private long lastTicks;

    public static readonly DependencyProperty IsPlayingProperty = DependencyProperty.Register(
        nameof(IsPlaying), typeof(bool), typeof(AudioSpectrumBar),
        new PropertyMetadata(false, (d, _) => ((AudioSpectrumBar)d).UpdateState()));

    public bool IsPlaying
    {
        get => (bool)GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }

    public AudioSpectrumBar()
    {
        Height = 30;
        IsHitTestVisible = false;
        for (int i = 0; i < BarCount; i++)
            smoothed[i] = Envelope[i] * 0.28;

        timer.Tick += OnTick;
        IsVisibleChanged += (_, _) => UpdateState();
        Unloaded += (_, _) => timer.Stop();
    }

    private void UpdateState()
    {
        if (!IsVisible)
        {
            timer.Stop();
            return;
        }
        lastTicks = Stopwatch.GetTimestamp();
        if (!timer.IsEnabled) timer.Start();
        InvalidateVisual();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (!IsVisible)
        {
            timer.Stop();
            return;
        }

        long now = Stopwatch.GetTimestamp();
        double dt = lastTicks == 0 ? 0.033 : Math.Clamp(Stopwatch.GetElapsedTime(lastTicks, now).TotalSeconds, 0.008, 0.08);
        lastTicks = now;

        double targetEnergy = IsPlaying ? 1.0 : 0.0;
        energy += (targetEnergy - energy) * Math.Min(1.0, dt * 6.5);
        if (Math.Abs(targetEnergy - energy) < 0.008) energy = targetEnergy;

        double t = Environment.TickCount64 / 210.0;
        double lerp = Math.Min(1.0, dt * 11.0);
        bool settling = false;

        for (int i = 0; i < BarCount; i++)
        {
            double baseLevel = Envelope[i];
            double rest = baseLevel * 0.28;
            double w1 = 0.5 + 0.5 * Math.Sin(t * 1.10 + i * 0.48);
            double w2 = 0.5 + 0.5 * Math.Sin(t * 0.68 - i * 0.33 + 1.3);
            double w3 = 0.5 + 0.5 * Math.Cos(t * 1.48 + i * 0.85);
            double active = baseLevel * (0.24 + 0.76 * (w1 * 0.50 + w2 * 0.32 + w3 * 0.18));

            double target = rest + (active - rest) * energy;
            smoothed[i] += (target - smoothed[i]) * lerp;
            if (!IsPlaying && Math.Abs(smoothed[i] - rest) > 0.006) settling = true;
        }

        InvalidateVisual();
        if (!IsPlaying && energy <= 0.008 && !settling)
            timer.Stop();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth;
        double height = ActualHeight;
        if (width < 10 || height < 4) return;

        double barWidth = Math.Clamp(width / (BarCount * 2.3), 2.0, 3.4);
        double spacing = (width - barWidth * BarCount) / (BarCount - 1);
        double maxBarHeight = height * 0.92;
        double minBarHeight = Math.Max(barWidth * 1.35, 3.6);
        double centerY = height * 0.5;
        double radius = barWidth * 0.5;

        for (int i = 0; i < BarCount; i++)
        {
            double barH = Math.Clamp(maxBarHeight * smoothed[i], minBarHeight, maxBarHeight);
            double left = i * (barWidth + spacing);
            double top = centerY - barH * 0.5;
            dc.DrawRoundedRectangle(SpectrumBrush, null, new Rect(left, top, barWidth, barH), radius, radius);
        }
    }

    private static double[] BuildEnvelope()
    {
        double[] values = new double[BarCount];
        double mid = (BarCount - 1) * 0.5;
        for (int i = 0; i < BarCount; i++)
        {
            double norm = (i - mid) / mid;
            double bell = Math.Exp(-norm * norm * 1.85);
            double texture = 0.72 + 0.28 * Math.Abs(Math.Sin(i * 1.17 + 0.4));
            values[i] = Math.Clamp(0.20 + 0.80 * bell * texture, 0.18, 1.0);
        }
        return values;
    }

    private static LinearGradientBrush CreateSpectrumBrush()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1)
        };
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(20, 94, 84), 0.0));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(37, 232, 164), 0.28));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(158, 252, 224), 0.50));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(37, 232, 164), 0.72));
        brush.GradientStops.Add(new GradientStop(Color.FromRgb(20, 94, 84), 1.0));
        brush.Freeze();
        return brush;
    }
}
