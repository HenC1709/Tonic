using Android.Content;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.OS;
using Android.Text;
using Android.Util;
using Android.Views;
using Android.Views.Accessibility;
using AndroidX.RecyclerView.Widget;
using Microsoft.Maui.Handlers;
using NativeColor = Android.Graphics.Color;
using NativePath = Android.Graphics.Path;
using NativeView = Android.Views.View;
using Paint = Android.Graphics.Paint;
using Rect = Android.Graphics.Rect;
using RectF = Android.Graphics.RectF;

namespace MusicLayer.Presentation.Maui.Platforms.Android;

internal sealed class LibraryTrackListHandler() : ViewHandler<LibraryTrackList, LibraryRecyclerView>(ListMapper, ListCommands)
{
    private static readonly IPropertyMapper<LibraryTrackList, LibraryTrackListHandler> ListMapper =
        new PropertyMapper<LibraryTrackList, LibraryTrackListHandler>(ViewMapper)
        {
            [nameof(LibraryTrackList.Items)] = (handler, view) => handler.PlatformView.SetItems(view.Items),
            [nameof(LibraryTrackList.ActiveTrack)] = (handler, view) => handler.PlatformView.SetActiveTrack(view.ActiveTrack),
            [nameof(LibraryTrackList.IsPlaying)] = (handler, view) => handler.PlatformView.SetIsPlaying(view.IsPlaying),
            [nameof(LibraryTrackList.ShowRowActions)] = (handler, view) => handler.PlatformView.SetShowRowActions(view.ShowRowActions)
        };

    private static readonly CommandMapper<LibraryTrackList, LibraryTrackListHandler> ListCommands =
        new(ViewCommandMapper)
        {
            [nameof(LibraryTrackList.RefreshRows)] = (handler, _, _) => handler.PlatformView.RefreshVisibleRows()
        };

    protected override LibraryRecyclerView CreatePlatformView() => new(Context);

    protected override void ConnectHandler(LibraryRecyclerView platformView)
    {
        base.ConnectHandler(platformView);
        platformView.TrackTapped = track => VirtualView.Tap(track);
        platformView.FavoriteTapped = track => VirtualView.TapFavorite(track);
        platformView.OptionsTapped = track => VirtualView.TapOptions(track);
    }

    protected override void DisconnectHandler(LibraryRecyclerView platformView)
    {
        platformView.SetItems([]);
        platformView.SetActiveTrack(null);
        platformView.SetIsPlaying(false);
        platformView.TrackTapped = null;
        platformView.FavoriteTapped = null;
        platformView.OptionsTapped = null;
        base.DisconnectHandler(platformView);
    }
}

internal sealed class LibraryRecyclerView : RecyclerView
{
    private readonly float density;
    private readonly LinearLayoutManager layoutManager;
    private readonly LibraryTrackAdapter adapter;
    private TaskCompletionSource? flingFinished;

    internal Action<LibraryTrack>? TrackTapped { get; set; }
    internal Action<LibraryTrack>? FavoriteTapped { get; set; }
    internal Action<LibraryTrack>? OptionsTapped { get; set; }

    public LibraryRecyclerView(Context context) : base(context)
    {
        var metrics = context.Resources!.DisplayMetrics!;
        density = metrics.Density;

        layoutManager = new LinearLayoutManager(context, LinearLayoutManager.Vertical, false)
        {
            ItemPrefetchEnabled = true,
            InitialPrefetchItemCount = 10
        };
        adapter = new LibraryTrackAdapter(
            WaitForFlingAsync,
            track => TrackTapped?.Invoke(track),
            track => FavoriteTapped?.Invoke(track),
            track => OptionsTapped?.Invoke(track));

        // Decouple completely from MAUI's outer CoordinatorLayout/AppBarLayout nested scroll interception.
        NestedScrollingEnabled = false;
        HasFixedSize = true;
        OverScrollMode = OverScrollMode.Never;
        VerticalScrollBarEnabled = true;
        HorizontalScrollBarEnabled = false;
        SetClipChildren(true);
        SetClipToPadding(false);
        SetPadding(0, 0, 0, (int)Math.Ceiling(12f * density));
        SetItemAnimator(null);
        SetItemViewCacheSize(16);
        GetRecycledViewPool().SetMaxRecycledViews(0, 24);
        SetLayoutManager(layoutManager);
        AddItemDecoration(new RowSpacingDecoration((int)Math.Round(8f * density)));
        AddOnScrollListener(new FlingPauseListener(this));
        SetAdapter(adapter);
    }

    public void SetItems(IReadOnlyList<LibraryTrack>? items)
    {
        StopScroll();
        adapter.Update(items ?? []);
        ScrollToPosition(0);
        SetFlinging(false);
    }

    public void SetActiveTrack(LibraryTrack? track)
    {
        if (!adapter.SetActiveTrack(track)) return;
        SyncVisibleRows();
    }

    public void SetIsPlaying(bool playing)
    {
        if (!adapter.SetIsPlaying(playing)) return;
        SyncVisibleRows();
    }

    public void SetShowRowActions(bool show)
    {
        if (!adapter.SetShowRowActions(show)) return;
        SyncVisibleRows();
    }

    public void RefreshVisibleRows()
    {
        for (int i = 0; i < ChildCount; i++)
        {
            if (GetChildAt(i) is not { } child) continue;
            if (GetChildViewHolder(child) is LibraryTrackAdapter.RowHolder holder)
                holder.Row.RefreshFromTrack();
            else
                child.Invalidate();
        }
    }

    private void SyncVisibleRows()
    {
        for (int i = 0; i < ChildCount; i++)
        {
            if (GetChildAt(i) is not { } child) continue;
            if (GetChildViewHolder(child) is LibraryTrackAdapter.RowHolder holder)
                holder.Row.UpdatePlaybackState(adapter.ActiveTrack, adapter.IsPlaying, adapter.ShowRowActions);
        }
    }

    protected override void OnDetachedFromWindow()
    {
        SetFlinging(false);
        base.OnDetachedFromWindow();
    }

    private Task WaitForFlingAsync() => flingFinished?.Task ?? Task.CompletedTask;

    private void SetFlinging(bool flinging)
    {
        if (flinging)
        {
            flingFinished ??= new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        else
        {
            var pending = flingFinished;
            flingFinished = null;
            pending?.TrySetResult();
        }
    }

    protected override void OnMeasure(int widthSpec, int heightSpec)
    {
        // MAUI passes AtMost for star-sized Grid cells; converting to Exactly hits RecyclerView's fast-path
        // and avoids running a redundant full child layout pass inside OnMeasure.
        if (MeasureSpec.GetMode(widthSpec) == MeasureSpecMode.AtMost)
            widthSpec = MeasureSpec.MakeMeasureSpec(MeasureSpec.GetSize(widthSpec), MeasureSpecMode.Exactly);
        if (MeasureSpec.GetMode(heightSpec) == MeasureSpecMode.AtMost)
            heightSpec = MeasureSpec.MakeMeasureSpec(MeasureSpec.GetSize(heightSpec), MeasureSpecMode.Exactly);
        base.OnMeasure(widthSpec, heightSpec);
    }

    private sealed class RowSpacingDecoration(int spacePx) : ItemDecoration
    {
        public override void GetItemOffsets(Rect outRect, NativeView view, RecyclerView parent, State state)
        {
            outRect.Set(0, 0, 0, spacePx);
        }
    }

    private sealed class FlingPauseListener(LibraryRecyclerView owner) : OnScrollListener
    {
        public override void OnScrollStateChanged(RecyclerView recyclerView, int newState) =>
            owner.SetFlinging(newState == ScrollStateSettling);
    }
}

internal sealed class LibraryTrackAdapter(
    Func<Task> waitForFling,
    Action<LibraryTrack> tapTrack,
    Action<LibraryTrack> tapFavorite,
    Action<LibraryTrack> tapOptions) : RecyclerView.Adapter
{
    private IReadOnlyList<LibraryTrack> items = [];

    public LibraryTrack? ActiveTrack { get; private set; }
    public bool IsPlaying { get; private set; }
    public bool ShowRowActions { get; private set; }

    public override int ItemCount => items.Count;

    public void Update(IReadOnlyList<LibraryTrack> updated)
    {
        items = updated;
        NotifyDataSetChanged();
    }

    public bool SetActiveTrack(LibraryTrack? current)
    {
        if (ReferenceEquals(ActiveTrack, current)) return false;
        ActiveTrack = current;
        return true;
    }

    public bool SetIsPlaying(bool playing)
    {
        if (IsPlaying == playing) return false;
        IsPlaying = playing;
        return true;
    }

    public bool SetShowRowActions(bool show)
    {
        if (ShowRowActions == show) return false;
        ShowRowActions = show;
        return true;
    }

    public override RecyclerView.ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType) =>
        new RowHolder(new LibrarySongRowView(parent.Context!, waitForFling, tapTrack, tapFavorite, tapOptions));

    public override void OnBindViewHolder(RecyclerView.ViewHolder holder, int position)
    {
        if (holder is RowHolder rowHolder)
        {
            var item = items[position];
            rowHolder.Row.Bind(item, position + 1, ReferenceEquals(item, ActiveTrack), IsPlaying, ShowRowActions);
        }
    }

    public override void OnViewRecycled(Java.Lang.Object holder)
    {
        if (holder is RowHolder rowHolder)
            rowHolder.Row.Unbind();
        base.OnViewRecycled(holder);
    }

    internal sealed class RowHolder(LibrarySongRowView row) : RecyclerView.ViewHolder(row)
    {
        public LibrarySongRowView Row { get; } = row;
    }
}

internal sealed class LibrarySongRowView : NativeView
{
    private enum PressZone
    {
        None,
        Row,
        Favorite,
        Options
    }

    private static readonly SemaphoreSlim DecodeGate = new(2, 2);

    private readonly float density;
    private readonly int rowHeightPx;
    private readonly Paint surface = new(PaintFlags.AntiAlias) { Color = NativeColor.Argb(184, 11, 29, 34) };
    private readonly Paint activeSurface = new(PaintFlags.AntiAlias) { Color = NativeColor.Rgb(16, 56, 50) };
    private readonly Paint pressWash = new(PaintFlags.AntiAlias) { Color = NativeColor.Argb(34, 37, 232, 164) };
    private readonly Paint border = new(PaintFlags.AntiAlias);
    private readonly Paint coverBackground = new(PaintFlags.AntiAlias) { Color = NativeColor.Rgb(10, 32, 37) };
    private readonly Paint coverBorder = new(PaintFlags.AntiAlias);
    private readonly Paint eqPaint = new(PaintFlags.AntiAlias) { Color = NativeColor.Rgb(37, 232, 164) };
    private readonly Paint heartFill = new(PaintFlags.AntiAlias) { Color = NativeColor.Rgb(37, 232, 164) };
    private readonly Paint heartStroke = new(PaintFlags.AntiAlias) { Color = NativeColor.Rgb(82, 112, 109) };
    private readonly Paint dotsPaint = new(PaintFlags.AntiAlias) { Color = NativeColor.Rgb(139, 168, 165) };
    private readonly Paint bitmapPaint = new(PaintFlags.FilterBitmap);
    private readonly TextPaint titlePaint = new(PaintFlags.AntiAlias) { Color = NativeColor.Rgb(242, 248, 247) };
    private readonly TextPaint creditsPaint = new(PaintFlags.AntiAlias) { Color = NativeColor.Rgb(139, 168, 165) };
    private readonly TextPaint durationPaint = new(PaintFlags.AntiAlias) { Color = NativeColor.Rgb(139, 168, 165), TextAlign = Paint.Align.Right };
    private readonly TextPaint numberPaint = new(PaintFlags.AntiAlias) { Color = NativeColor.Rgb(82, 112, 109), TextAlign = Paint.Align.Center };
    private readonly Drawable? fallback;
    private readonly Func<Task> waitForFling;
    private readonly RectF cardRect = new();
    private readonly RectF destination = new();
    private readonly RectF eqBarRect = new();
    private readonly NativePath heartPath = new();

    private LibraryTrack? track;
    private Bitmap? cover;
    private string title = "";
    private string credits = "";
    private string number = "";
    private bool active;
    private bool playing;
    private float eqEnergy;
    private long eqLastFrameMs;
    private bool showActions;
    private float lastTouchX = -1f;
    private PressZone pressedZone;
    private int version;

    public LibrarySongRowView(
        Context context,
        Func<Task> waitForFling,
        Action<LibraryTrack> tapTrack,
        Action<LibraryTrack> tapFavorite,
        Action<LibraryTrack> tapOptions) : base(context)
    {
        this.waitForFling = waitForFling;
        var metrics = context.Resources!.DisplayMetrics!;
        density = metrics.Density;

        border.SetStyle(Paint.Style.Stroke);
        border.StrokeWidth = Math.Max(1f, density * 0.9f);
        coverBorder.SetStyle(Paint.Style.Stroke);
        coverBorder.StrokeWidth = Math.Max(1f, density * 0.85f);
        heartStroke.SetStyle(Paint.Style.Stroke);
        heartStroke.StrokeWidth = Math.Max(1.4f, density * 1.55f);
        heartStroke.StrokeCap = Paint.Cap.Round;
        heartStroke.StrokeJoin = Paint.Join.Round;

        titlePaint.SetTypeface(Typeface.DefaultBold);
        titlePaint.TextSize = TypedValue.ApplyDimension(ComplexUnitType.Sp, 14, metrics);
        creditsPaint.TextSize = TypedValue.ApplyDimension(ComplexUnitType.Sp, 12, metrics);
        durationPaint.TextSize = TypedValue.ApplyDimension(ComplexUnitType.Sp, 11, metrics);
        numberPaint.TextSize = TypedValue.ApplyDimension(ComplexUnitType.Sp, 11, metrics);

        rowHeightPx = (int)Math.Ceiling(Math.Max(Dp(66), titlePaint.TextSize + creditsPaint.TextSize + Dp(26)));
        fallback = context.GetDrawable(Resource.Drawable.sixteenth_notes)?.Mutate();
        LayoutParameters = new RecyclerView.LayoutParams(ViewGroup.LayoutParams.MatchParent, rowHeightPx);
        Clickable = true;
        Focusable = true;
        ImportantForAccessibility = ImportantForAccessibility.Yes;

        Click += (_, _) =>
        {
            if (track is not { } item) return;
            var zone = ResolveZone(lastTouchX);
            if (zone == PressZone.Options) tapOptions(item);
            else if (zone == PressZone.Favorite) tapFavorite(item);
            else tapTrack(item);
        };
    }

    private float Dp(float value) => value * density;

    public void Bind(LibraryTrack value, int position, bool isActive, bool isPlaying, bool showRowActions)
    {
        int request = ++version;
        track = value;
        number = position.ToString();
        showActions = showRowActions;
        pressedZone = PressZone.None;
        ApplyActiveStyle(isActive, isPlaying);
        UpdateText(value);

        string? path = value.ArtworkPath;
        cover = path is null ? null : LibraryCoverCache.Find(path);
        if (path is not null && cover is null)
            _ = LoadCoverAsync(path, request);

        Invalidate();
    }

    public void RefreshFromTrack()
    {
        if (track is null) return;
        if (cover is null && track.ArtworkPath is { } path)
        {
            cover = LibraryCoverCache.Find(path);
            if (cover is null)
                _ = LoadCoverAsync(path, version);
        }
        Invalidate();
    }

    public void UpdatePlaybackState(LibraryTrack? activeTrack, bool isPlaying, bool showRowActions)
    {
        if (track is null) return;
        bool isActive = ReferenceEquals(track, activeTrack);
        bool layoutChanged = showActions != showRowActions;
        showActions = showRowActions;
        ApplyActiveStyle(isActive, isPlaying);
        if (layoutChanged) UpdateText(track);
        Invalidate();
    }

    private void ApplyActiveStyle(bool isActive, bool isPlaying)
    {
        active = isActive;
        playing = isActive && isPlaying;
        if (playing) eqLastFrameMs = SystemClock.UptimeMillis();
        else if (!isActive) eqEnergy = 0f;
        titlePaint.Color = isActive ? NativeColor.Rgb(37, 232, 164) : NativeColor.Rgb(242, 248, 247);
        border.Color = isActive ? NativeColor.Argb(105, 37, 232, 164) : NativeColor.Argb(44, 45, 226, 168);
        coverBorder.Color = isActive ? NativeColor.Argb(96, 37, 232, 164) : NativeColor.Argb(32, 255, 255, 255);
    }

    public void Unbind()
    {
        ++version;
        track = null;
        cover = null;
        title = "";
        credits = "";
        active = false;
        playing = false;
        eqEnergy = 0f;
        eqLastFrameMs = 0;
        pressedZone = PressZone.None;
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e is not null)
        {
            switch (e.ActionMasked)
            {
                case MotionEventActions.Down:
                    lastTouchX = e.GetX();
                    pressedZone = ResolveZone(lastTouchX);
                    Invalidate();
                    break;
                case MotionEventActions.Up:
                    lastTouchX = e.GetX();
                    pressedZone = PressZone.None;
                    Invalidate();
                    break;
                case MotionEventActions.Cancel:
                    pressedZone = PressZone.None;
                    Invalidate();
                    break;
            }
        }
        return base.OnTouchEvent(e);
    }

    private PressZone ResolveZone(float x)
    {
        if (!showActions || Width <= 0 || x < 0f) return PressZone.Row;
        if (x >= Width - Dp(38)) return PressZone.Options;
        if (x >= Width - Dp(78)) return PressZone.Favorite;
        return PressZone.Row;
    }

    public override void OnInitializeAccessibilityNodeInfo(AccessibilityNodeInfo? info)
    {
        base.OnInitializeAccessibilityNodeInfo(info);
        if (info is not null && track is not null)
        {
            string fav = track.Row.IsFavorite ? " Favorita." : "";
            info.ContentDescription = active
                ? $"{track.AccessibilityLabel}. Pista activa.{fav}"
                : $"{track.AccessibilityLabel}.{fav}";
        }
    }

    private async Task LoadCoverAsync(string path, int request)
    {
        await waitForFling().ConfigureAwait(false);
        if (request != Volatile.Read(ref version)) return;

        Bitmap? bitmap = await Task.Run(async () =>
        {
            if (request != Volatile.Read(ref version)) return null;
            await DecodeGate.WaitAsync().ConfigureAwait(false);
            try
            {
                return request == Volatile.Read(ref version) ? LibraryCoverCache.Load(path) : null;
            }
            finally
            {
                DecodeGate.Release();
            }
        }).ConfigureAwait(false);

        if (bitmap is not null && request == Volatile.Read(ref version))
        {
            Post(() =>
            {
                if (request != version) return;
                cover = bitmap;
                Invalidate();
            });
        }
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        SetMeasuredDimension(MeasureSpec.GetSize(widthMeasureSpec), rowHeightPx);
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        float halfStroke = border.StrokeWidth * 0.5f;
        cardRect.Set(halfStroke, halfStroke, w - halfStroke, h - halfStroke);
        activeSurface.SetShader(new LinearGradient(
            0f, 0f, Math.Max(1f, w), 0f,
            NativeColor.Argb(52, 37, 232, 164),
            NativeColor.Argb(218, 11, 29, 34),
            Shader.TileMode.Clamp!));

        float coverSize = Dp(44);
        float coverTop = (h - coverSize) * 0.5f;
        destination.Set(Dp(36), coverTop, Dp(36) + coverSize, coverTop + coverSize);

        int iconSize = (int)Dp(22);
        int iconTop = (h - iconSize) / 2;
        int iconLeft = (int)(Dp(36) + (coverSize - iconSize) * 0.5f);
        fallback?.SetBounds(iconLeft, iconTop, iconLeft + iconSize, iconTop + iconSize);

        BuildHeartPath(w - Dp(58), h * 0.5f, Dp(15.5f));
        if (track is not null) UpdateText(track);
    }

    private void BuildHeartPath(float cx, float cy, float size)
    {
        heartPath.Reset();
        float half = size * 0.5f;
        float topY = cy - size * 0.16f;
        float bottomY = cy + half * 0.92f;
        float leftX = cx - half;
        float rightX = cx + half;

        heartPath.MoveTo(cx, bottomY);
        heartPath.CubicTo(cx - size * 0.12f, cy + size * 0.24f, leftX, cy + size * 0.06f, leftX, topY);
        heartPath.CubicTo(leftX, cy - half * 0.96f, cx - size * 0.04f, cy - half * 0.96f, cx, cy - size * 0.24f);
        heartPath.CubicTo(cx + size * 0.04f, cy - half * 0.96f, rightX, cy - half * 0.96f, rightX, topY);
        heartPath.CubicTo(rightX, cy + size * 0.06f, cx + size * 0.12f, cy + size * 0.24f, cx, bottomY);
        heartPath.Close();
    }

    private void UpdateText(LibraryTrack current)
    {
        if (Width <= 0)
        {
            title = current.Title;
            credits = current.Credits;
            return;
        }

        if (current.CachedDurationWidth < 0f)
            current.CachedDurationWidth = durationPaint.MeasureText(current.Duration);

        float rightReserved = showActions ? Dp(82) : Dp(14);
        int availablePx = (int)(Width - rightReserved - current.CachedDurationWidth - Dp(10) - Dp(92));
        if (availablePx <= 0)
        {
            title = "";
            credits = "";
            return;
        }

        if (current.CachedTextWidth != availablePx)
        {
            current.CachedTitle = TextUtils.Ellipsize(current.Title, titlePaint, availablePx, TextUtils.TruncateAt.End!) ?? "";
            current.CachedCredits = TextUtils.Ellipsize(current.Credits, creditsPaint, availablePx, TextUtils.TruncateAt.End!) ?? "";
            current.CachedTextWidth = availablePx;
        }

        title = current.CachedTitle;
        credits = current.CachedCredits;
    }

    protected override void OnDraw(Canvas canvas)
    {
        if (track is null) return;

        float corner = Dp(16);
        canvas.DrawRoundRect(cardRect, corner, corner, active ? activeSurface : surface);
        if (pressedZone == PressZone.Row)
            canvas.DrawRoundRect(cardRect, corner, corner, pressWash);
        canvas.DrawRoundRect(cardRect, corner, corner, border);

        float middle = Height * 0.5f;

        if (active)
        {
            DrawEqualizer(canvas, Dp(20), middle);
        }
        else
        {
            canvas.DrawText(number, Dp(20), middle - (numberPaint.Ascent() + numberPaint.Descent()) * 0.5f, numberPaint);
        }

        float coverCorner = Dp(10);
        if (cover is { IsRecycled: false } bitmap)
        {
            canvas.DrawBitmap(bitmap, null, destination, bitmapPaint);
        }
        else
        {
            canvas.DrawRoundRect(destination, coverCorner, coverCorner, coverBackground);
            fallback?.Draw(canvas);
        }
        canvas.DrawRoundRect(destination, coverCorner, coverCorner, coverBorder);

        float titleBaseline = middle - Dp(4);
        float creditsBaseline = middle + creditsPaint.TextSize + Dp(1);
        canvas.DrawText(title, Dp(92), titleBaseline, titlePaint);
        canvas.DrawText(credits, Dp(92), creditsBaseline, creditsPaint);

        float durationX = showActions ? Width - Dp(82) : Width - Dp(14);
        float durationBaseline = middle - (durationPaint.Ascent() + durationPaint.Descent()) * 0.5f;
        canvas.DrawText(track.Duration, durationX, durationBaseline, durationPaint);

        if (showActions)
        {
            float heartCenterX = Width - Dp(58);
            if (pressedZone == PressZone.Favorite)
                canvas.DrawCircle(heartCenterX, middle, Dp(18), pressWash);
            canvas.DrawPath(heartPath, track.Row.IsFavorite ? heartFill : heartStroke);

            float dotsCenterX = Width - Dp(21);
            if (pressedZone == PressZone.Options)
                canvas.DrawCircle(dotsCenterX, middle, Dp(16), pressWash);
            float dotRadius = Dp(1.55f);
            float dotGap = Dp(4.8f);
            canvas.DrawCircle(dotsCenterX - dotGap, middle, dotRadius, dotsPaint);
            canvas.DrawCircle(dotsCenterX, middle, dotRadius, dotsPaint);
            canvas.DrawCircle(dotsCenterX + dotGap, middle, dotRadius, dotsPaint);
        }

        if (active && (playing || eqEnergy > 0.01f) && IsAttachedToWindow)
            PostInvalidateOnAnimation();
    }

    private void DrawEqualizer(Canvas canvas, float centerX, float middleY)
    {
        long now = SystemClock.UptimeMillis();
        float dt = eqLastFrameMs == 0 ? 0.016f : Math.Clamp((now - eqLastFrameMs) / 1000f, 0.004f, 0.05f);
        eqLastFrameMs = now;

        float target = playing ? 1f : 0f;
        eqEnergy += (target - eqEnergy) * Math.Min(1f, dt * 7f);
        if (Math.Abs(target - eqEnergy) < 0.01f) eqEnergy = target;

        float barWidth = Dp(2.6f);
        float gap = Dp(2.2f);
        float maxHeight = Dp(14f);
        float bottom = middleY + maxHeight * 0.5f;
        float radius = barWidth * 0.5f;
        float startX = centerX - (barWidth * 1.5f + gap);

        double phase = now / 185.0;
        for (int i = 0; i < 3; i++)
        {
            float rest = i switch { 0 => 0.42f, 1 => 0.68f, _ => 0.34f };
            float live = (float)(0.28 + 0.72 * (0.5 + 0.5 * Math.Sin(phase + i * 1.75)));
            float level = rest + (live - rest) * eqEnergy;
            float height = Math.Max(barWidth, maxHeight * level);
            float left = startX + i * (barWidth + gap);
            eqBarRect.Set(left, bottom - height, left + barWidth, bottom);
            canvas.DrawRoundRect(eqBarRect, radius, radius, eqPaint);
        }
    }
}
