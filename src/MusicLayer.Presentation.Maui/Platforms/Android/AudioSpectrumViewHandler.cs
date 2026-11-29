using Android.Content;
using Android.Graphics;
using Android.OS;
using Microsoft.Maui.Handlers;
using NativeColor = Android.Graphics.Color;
using NativeView = Android.Views.View;
using Paint = Android.Graphics.Paint;
using RectF = Android.Graphics.RectF;

namespace MusicLayer.Presentation.Maui.Platforms.Android;

internal sealed class AudioSpectrumViewHandler() : ViewHandler<AudioSpectrumView, AudioSpectrumNativeView>(SpectrumMapper)
{
    private static readonly IPropertyMapper<AudioSpectrumView, AudioSpectrumViewHandler> SpectrumMapper =
        new PropertyMapper<AudioSpectrumView, AudioSpectrumViewHandler>(ViewMapper)
        {
            [nameof(AudioSpectrumView.IsPlaying)] = (handler, view) => handler.PlatformView.SetPlaying(view.IsPlaying)
        };

    protected override AudioSpectrumNativeView CreatePlatformView() => new(Context);
}

internal sealed class AudioSpectrumNativeView : NativeView
{
    private const int BarCount = 34;

    private static readonly float[] Envelope = BuildEnvelope();
    private static readonly int[] GradientColors =
    [
        NativeColor.Rgb(20, 94, 84).ToArgb(),
        NativeColor.Rgb(37, 232, 164).ToArgb(),
        NativeColor.Rgb(158, 252, 224).ToArgb(),
        NativeColor.Rgb(37, 232, 164).ToArgb(),
        NativeColor.Rgb(20, 94, 84).ToArgb()
    ];
    private static readonly float[] GradientStops = [0f, 0.28f, 0.5f, 0.72f, 1f];

    private readonly float density;
    private readonly Paint barPaint = new(PaintFlags.AntiAlias) { Color = NativeColor.Rgb(37, 232, 164) };
    private readonly RectF barRect = new();
    private readonly float[] smoothed = new float[BarCount];
    private bool playing;
    private float energy;
    private long lastFrameMs;

    public AudioSpectrumNativeView(Context context) : base(context)
    {
        density = context.Resources!.DisplayMetrics!.Density;
        ImportantForAccessibility = global::Android.Views.ImportantForAccessibility.No;
        for (int i = 0; i < BarCount; i++)
            smoothed[i] = Envelope[i] * 0.30f;
    }

    public void SetPlaying(bool isPlaying)
    {
        if (playing == isPlaying) return;
        playing = isPlaying;
        lastFrameMs = SystemClock.UptimeMillis();
        Invalidate();
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        if (h <= 0) return;
        barPaint.SetShader(new LinearGradient(
            0f, 0f, 0f, h,
            GradientColors,
            GradientStops,
            Shader.TileMode.Clamp!));
    }

    protected override void OnDraw(Canvas canvas)
    {
        int width = Width;
        int height = Height;
        if (width <= 0 || height <= 0) return;

        long now = SystemClock.UptimeMillis();
        float dt = lastFrameMs == 0 ? 0.016f : Math.Clamp((now - lastFrameMs) / 1000f, 0.004f, 0.05f);
        lastFrameMs = now;

        float targetEnergy = playing ? 1f : 0f;
        energy += (targetEnergy - energy) * Math.Min(1f, dt * 6.5f);
        if (Math.Abs(targetEnergy - energy) < 0.008f) energy = targetEnergy;

        float barWidth = Math.Max(2f * density, Math.Min(3.4f * density, width / (BarCount * 2.3f)));
        float spacing = (width - barWidth * BarCount) / (BarCount - 1);
        float maxBarHeight = height * 0.92f;
        float minBarHeight = Math.Max(barWidth * 1.35f, 3.8f * density);
        float centerY = height * 0.5f;
        float radius = barWidth * 0.5f;

        double t = now / 210.0;
        float lerp = Math.Min(1f, dt * 11f);
        bool settling = false;

        for (int i = 0; i < BarCount; i++)
        {
            float baseLevel = Envelope[i];
            float rest = baseLevel * 0.30f;

            double wave1 = 0.5 + 0.5 * Math.Sin(t * 1.10 + i * 0.48);
            double wave2 = 0.5 + 0.5 * Math.Sin(t * 0.68 - i * 0.33 + 1.3);
            double wave3 = 0.5 + 0.5 * Math.Cos(t * 1.48 + i * 0.85);
            float activeLevel = baseLevel * (float)(0.24 + 0.76 * (wave1 * 0.50 + wave2 * 0.32 + wave3 * 0.18));

            float target = rest + (activeLevel - rest) * energy;
            smoothed[i] += (target - smoothed[i]) * lerp;
            if (!playing && Math.Abs(smoothed[i] - rest) > 0.006f) settling = true;

            float barHeight = Math.Clamp(maxBarHeight * smoothed[i], minBarHeight, maxBarHeight);
            float left = i * (barWidth + spacing);
            float top = centerY - barHeight * 0.5f;
            barRect.Set(left, top, left + barWidth, top + barHeight);
            canvas.DrawRoundRect(barRect, radius, radius, barPaint);
        }

        if ((playing || energy > 0.008f || settling) && IsAttachedToWindow)
            PostInvalidateOnAnimation();
    }

    private static float[] BuildEnvelope()
    {
        float[] values = new float[BarCount];
        float mid = (BarCount - 1) * 0.5f;
        for (int i = 0; i < BarCount; i++)
        {
            float normalized = (i - mid) / mid;
            float bell = (float)Math.Exp(-normalized * normalized * 1.85);
            float texture = 0.72f + 0.28f * (float)Math.Abs(Math.Sin(i * 1.17 + 0.4));
            values[i] = Math.Clamp(0.20f + 0.80f * bell * texture, 0.18f, 1.0f);
        }
        return values;
    }
}
