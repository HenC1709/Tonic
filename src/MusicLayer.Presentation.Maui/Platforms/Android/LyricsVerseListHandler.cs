using Android.Animation;
using Android.Content;
using Android.Content.Res;
using Android.Graphics;
using Android.Graphics.Drawables;
using Android.Util;
using Android.Views;
using Android.Views.Accessibility;
using Android.Views.Animations;
using Android.Widget;
using AndroidX.RecyclerView.Widget;
using Microsoft.Maui.Handlers;
using MusicLayer.Shared.ViewModels;
using NativeColor = Android.Graphics.Color;
using NativeView = Android.Views.View;
using Paint = Android.Graphics.Paint;
using Rect = Android.Graphics.Rect;
using RectF = Android.Graphics.RectF;

namespace MusicLayer.Presentation.Maui.Platforms.Android;

internal sealed class LyricsVerseListHandler() : ViewHandler<LyricsVerseList, LyricsRecyclerView>(ListMapper, ListCommands)
{
    private static readonly IPropertyMapper<LyricsVerseList, LyricsVerseListHandler> ListMapper =
        new PropertyMapper<LyricsVerseList, LyricsVerseListHandler>(ViewMapper)
        {
            [nameof(LyricsVerseList.Rows)] = (handler, view) => handler.PlatformView.SetRows(view.Rows),
            [nameof(LyricsVerseList.ActiveLineIndex)] = (handler, view) => handler.PlatformView.SetActiveLineIndex(view.ActiveLineIndex),
            [nameof(LyricsVerseList.DimInactive)] = (handler, view) => handler.PlatformView.SetDimInactive(view.DimInactive),
            [nameof(LyricsVerseList.FollowActive)] = (handler, view) => handler.PlatformView.SetFollowActive(view.FollowActive)
        };

    private static readonly CommandMapper<LyricsVerseList, LyricsVerseListHandler> ListCommands =
        new(ViewCommandMapper)
        {
            [nameof(LyricsVerseList.JumpToActive)] = (handler, _, args) => handler.PlatformView.JumpToActive(args is true)
        };

    protected override LyricsRecyclerView CreatePlatformView() => new(Context);

    protected override void ConnectHandler(LyricsRecyclerView platformView)
    {
        base.ConnectHandler(platformView);
        platformView.VerseTapped = row => VirtualView.Tap(row);
        platformView.ManualScrollChanged = manual => VirtualView.SetManualScrolling(manual);
    }

    protected override void DisconnectHandler(LyricsRecyclerView platformView)
    {
        platformView.VerseTapped = null;
        platformView.ManualScrollChanged = null;
        platformView.SetRows([]);
        base.DisconnectHandler(platformView);
    }
}

internal enum VerseVisualState
{
    Past,
    Active,
    Next,
    Future
}

internal readonly record struct DisplayVerse(LyricRow Row, int SourceIndex);

internal sealed class LyricsRecyclerView : RecyclerView
{
    private const long ManualPauseDurationMs = 5000;

    private readonly float density;
    private readonly LinearLayoutManager layoutManager;
    private readonly LyricsAdapter adapter;
    private readonly VerseEdgeDecoration edgeDecoration;
    private readonly DecelerateInterpolator scrollInterpolator = new(2.2f);

    private IReadOnlyList<LyricRow> sourceRows = [];
    private DisplayVerse[] displayVerses = [];
    private int sourceActiveIndex = -1;
    private int activeDisplayIndex = -1;
    private int lastPassedDisplayIndex = -1;
    private int followedDisplayIndex = -1;
    private bool dimInactive = true;
    private bool followActive = true;
    private bool manualScrollPaused;
    private long manualPauseUntil;
    private int resumeToken;

    internal Action<LyricRow>? VerseTapped { get; set; }
    internal Action<bool>? ManualScrollChanged { get; set; }

    public LyricsRecyclerView(Context context) : base(context)
    {
        density = context.Resources!.DisplayMetrics!.Density;
        layoutManager = new LinearLayoutManager(context, LinearLayoutManager.Vertical, false)
        {
            ItemPrefetchEnabled = true,
            InitialPrefetchItemCount = 6
        };
        adapter = new LyricsAdapter(OnRowTapped);
        edgeDecoration = new VerseEdgeDecoration((int)Math.Round(6f * density));

        NestedScrollingEnabled = false;
        OverScrollMode = OverScrollMode.Never;
        VerticalScrollBarEnabled = false;
        HorizontalScrollBarEnabled = false;
        SetClipChildren(true);
        VerticalFadingEdgeEnabled = true;
        SetFadingEdgeLength((int)Math.Round(64f * density));
        SetPadding(0, 0, 0, 0);
        SetItemAnimator(null);
        SetItemViewCacheSize(12);
        SetLayoutManager(layoutManager);
        AddItemDecoration(edgeDecoration);
        AddOnScrollListener(new ManualScrollListener(this));
        SetAdapter(adapter);
    }

    public void SetRows(IReadOnlyList<LyricRow>? rows)
    {
        var updated = rows ?? [];
        if (ReferenceEquals(sourceRows, updated)) return;
        sourceRows = updated;

        List<DisplayVerse> filtered = new(updated.Count);
        for (int i = 0; i < updated.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(updated[i].Text))
                filtered.Add(new DisplayVerse(updated[i], i));
        }

        displayVerses = filtered.ToArray();
        activeDisplayIndex = -1;
        lastPassedDisplayIndex = -1;
        followedDisplayIndex = -1;
        SetManualPause(false);

        StopScroll();
        adapter.Update(displayVerses, dimInactive);
        if (displayVerses.Length > 0)
            ScrollToPosition(0);

        ApplyActiveIndex(sourceActiveIndex, immediate: true);
    }

    public void SetActiveLineIndex(int index)
    {
        sourceActiveIndex = index;
        ApplyActiveIndex(index, immediate: followedDisplayIndex < 0);
    }

    public void SetDimInactive(bool dim)
    {
        if (dimInactive == dim) return;
        dimInactive = dim;
        adapter.SetDimInactive(dim);
        RefreshVisibleHolders(animate: false);
    }

    public void SetFollowActive(bool follow)
    {
        if (followActive == follow) return;
        followActive = follow;
        if (!follow)
        {
            SetManualPause(false);
        }
        else if (activeDisplayIndex >= 0)
        {
            FollowActiveVerse(immediate: false);
        }
    }

    public void JumpToActive(bool immediate)
    {
        SetManualPause(false);
        followedDisplayIndex = -1;
        if (activeDisplayIndex >= 0)
            ScrollToDisplayIndex(activeDisplayIndex, immediate);
    }

    private void ApplyActiveIndex(int sourceIndex, bool immediate)
    {
        int nextActive = -1;
        int nextLastPassed = -1;

        if (sourceIndex >= 0 && displayVerses.Length > 0)
        {
            for (int i = 0; i < displayVerses.Length; i++)
            {
                int mapped = displayVerses[i].SourceIndex;
                if (mapped == sourceIndex)
                {
                    nextActive = i;
                    nextLastPassed = i - 1;
                    break;
                }
                if (mapped < sourceIndex)
                {
                    nextLastPassed = i;
                }
                else
                {
                    break;
                }
            }
        }

        bool stateChanged = nextActive != activeDisplayIndex || nextLastPassed != lastPassedDisplayIndex;
        activeDisplayIndex = nextActive;
        lastPassedDisplayIndex = nextLastPassed;

        if (stateChanged)
        {
            adapter.SetActiveState(activeDisplayIndex, lastPassedDisplayIndex);
            RefreshVisibleHolders(animate: !immediate);
        }

        if (activeDisplayIndex >= 0)
        {
            if (stateChanged)
                Post(() => FollowActiveVerse(immediate));
            else
                FollowActiveVerse(immediate);
        }
    }

    private void RefreshVisibleHolders(bool animate)
    {
        for (int i = 0; i < ChildCount; i++)
        {
            if (GetChildAt(i) is not { } child) continue;
            if (GetChildViewHolder(child) is VerseHolder holder)
            {
                int position = holder.BindingAdapterPosition;
                if (position >= 0 && position < displayVerses.Length)
                    holder.Row.ApplyVisualState(adapter.GetVisualState(position), dimInactive, animate);
            }
        }
    }

    private void FollowActiveVerse(bool immediate)
    {
        if (!followActive || activeDisplayIndex < 0 || Width <= 0 || Height <= 0) return;

        if (manualScrollPaused)
        {
            if (Environment.TickCount64 < manualPauseUntil) return;
            SetManualPause(false);
        }

        if (!immediate && activeDisplayIndex == followedDisplayIndex) return;
        ScrollToDisplayIndex(activeDisplayIndex, immediate);
    }

    private void ScrollToDisplayIndex(int targetIndex, bool immediate)
    {
        if ((uint)targetIndex >= (uint)displayVerses.Length || IsComputingLayout || Height <= 0) return;

        int targetTopPx = targetIndex == 0
            ? (int)Math.Round(6f * density)
            : (int)Math.Round(Height * 0.22f);

        StopScroll();
        int firstVisible = layoutManager.FindFirstVisibleItemPosition();
        if (immediate || firstVisible == NoPosition || Math.Abs(targetIndex - firstVisible) > 12)
        {
            layoutManager.ScrollToPositionWithOffset(targetIndex, targetTopPx);
        }
        else if (layoutManager.FindViewByPosition(targetIndex) is { } targetView)
        {
            int dy = layoutManager.GetDecoratedTop(targetView) - targetTopPx;
            if (Math.Abs(dy) > 2)
                SmoothScrollBy(0, dy, scrollInterpolator, 400);
        }
        else
        {
            var scroller = new ReadingZoneSmoothScroller(Context!, targetTopPx)
            {
                TargetPosition = targetIndex
            };
            layoutManager.StartSmoothScroll(scroller);
        }

        followedDisplayIndex = targetIndex;
    }

    private void OnUserDragStarted()
    {
        if (!followActive || activeDisplayIndex < 0) return;
        manualPauseUntil = Environment.TickCount64 + ManualPauseDurationMs;
        followedDisplayIndex = -1;
        SetManualPause(true);

        int token = ++resumeToken;
        PostDelayed(() =>
        {
            if (token != resumeToken || !manualScrollPaused) return;
            if (ScrollState == ScrollStateDragging) return;
            if (Environment.TickCount64 >= manualPauseUntil)
            {
                SetManualPause(false);
                if (followActive && activeDisplayIndex >= 0)
                    ScrollToDisplayIndex(activeDisplayIndex, immediate: false);
            }
        }, ManualPauseDurationMs + 120);
    }

    private void SetManualPause(bool paused)
    {
        if (manualScrollPaused == paused) return;
        manualScrollPaused = paused;
        if (!paused) resumeToken++;
        ManualScrollChanged?.Invoke(paused);
    }

    private void OnRowTapped(LyricRow row)
    {
        SetManualPause(false);
        followedDisplayIndex = -1;
        VerseTapped?.Invoke(row);
    }

    protected override void OnMeasure(int widthSpec, int heightSpec)
    {
        if (MeasureSpec.GetMode(widthSpec) == MeasureSpecMode.AtMost)
            widthSpec = MeasureSpec.MakeMeasureSpec(MeasureSpec.GetSize(widthSpec), MeasureSpecMode.Exactly);
        if (MeasureSpec.GetMode(heightSpec) == MeasureSpecMode.AtMost)
            heightSpec = MeasureSpec.MakeMeasureSpec(MeasureSpec.GetSize(heightSpec), MeasureSpecMode.Exactly);
        base.OnMeasure(widthSpec, heightSpec);
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        if (h <= 0) return;

        int bottomSpacer = Math.Max((int)Math.Round(120f * density), (int)Math.Round(h * 0.42f));
        if (edgeDecoration.BottomSpacerPx != bottomSpacer)
        {
            edgeDecoration.BottomSpacerPx = bottomSpacer;
            Post(InvalidateItemDecorations);
        }

        if (activeDisplayIndex >= 0 && followedDisplayIndex != activeDisplayIndex)
            Post(() => FollowActiveVerse(immediate: true));
    }

    protected override void OnDetachedFromWindow()
    {
        resumeToken++;
        base.OnDetachedFromWindow();
    }

    private sealed class VerseEdgeDecoration(int topSpacerPx) : ItemDecoration
    {
        public int BottomSpacerPx { get; set; }

        public override void GetItemOffsets(Rect outRect, NativeView view, RecyclerView parent, State state)
        {
            int position = parent.GetChildAdapterPosition(view);
            int count = state.ItemCount;
            int top = position == 0 ? topSpacerPx : 0;
            int bottom = count > 0 && position == count - 1 ? BottomSpacerPx : 0;
            outRect.Set(0, top, 0, bottom);
        }
    }

    private sealed class ManualScrollListener(LyricsRecyclerView owner) : OnScrollListener
    {
        public override void OnScrollStateChanged(RecyclerView recyclerView, int newState)
        {
            if (newState == ScrollStateDragging)
                owner.OnUserDragStarted();
        }
    }

    private sealed class ReadingZoneSmoothScroller(Context context, int topOffsetPx) : LinearSmoothScroller(context)
    {
        public override int CalculateDtToFit(int viewStart, int viewEnd, int boxStart, int boxEnd, int snapPreference) =>
            (boxStart + topOffsetPx) - viewStart;

        protected override int CalculateTimeForDeceleration(int dx) =>
            Math.Clamp(base.CalculateTimeForDeceleration(dx), 220, 400);
    }

    private sealed class LyricsAdapter(Action<LyricRow> tapRow) : Adapter
    {
        private DisplayVerse[] items = [];
        private int activeIndex = -1;
        private int lastPassedIndex = -1;
        private bool dimInactive = true;

        public override int ItemCount => items.Length;

        public void Update(DisplayVerse[] updated, bool dim)
        {
            items = updated;
            activeIndex = -1;
            lastPassedIndex = -1;
            dimInactive = dim;
            NotifyDataSetChanged();
        }

        public void SetActiveState(int active, int lastPassed)
        {
            activeIndex = active;
            lastPassedIndex = lastPassed;
        }

        public void SetDimInactive(bool dim) => dimInactive = dim;

        public VerseVisualState GetVisualState(int position)
        {
            if (position == activeIndex) return VerseVisualState.Active;
            if (activeIndex >= 0)
            {
                if (position < activeIndex) return VerseVisualState.Past;
                if (position == activeIndex + 1) return VerseVisualState.Next;
                return VerseVisualState.Future;
            }
            if (lastPassedIndex >= 0 && position <= lastPassedIndex)
                return VerseVisualState.Past;
            return VerseVisualState.Future;
        }

        public override ViewHolder OnCreateViewHolder(ViewGroup parent, int viewType) =>
            new VerseHolder(new LyricVerseRowView(parent.Context!, tapRow));

        public override void OnBindViewHolder(ViewHolder holder, int position)
        {
            if (holder is VerseHolder verseHolder)
                verseHolder.Row.Bind(items[position].Row, GetVisualState(position), dimInactive);
        }

        public override void OnViewRecycled(Java.Lang.Object holder)
        {
            if (holder is VerseHolder verseHolder)
                verseHolder.Row.Unbind();
            base.OnViewRecycled(holder);
        }
    }

    private sealed class VerseHolder(LyricVerseRowView row) : ViewHolder(row)
    {
        public LyricVerseRowView Row { get; } = row;
    }
}

internal sealed class LyricVerseRowView : FrameLayout
{
    private static readonly NativeColor ActiveInk = NativeColor.Rgb(242, 248, 247);
    private static readonly NativeColor ActiveGlow = NativeColor.Argb(85, 37, 232, 164);
    private static readonly NativeColor PastDimInk = NativeColor.Argb(96, 139, 168, 165);
    private static readonly NativeColor NextDimInk = NativeColor.Argb(152, 139, 168, 165);
    private static readonly NativeColor FutureDimInk = NativeColor.Argb(120, 139, 168, 165);
    private static readonly NativeColor UndimmedInk = NativeColor.Argb(215, 242, 248, 247);

    private readonly float density;
    private readonly GlowAccentBar accentBar;
    private readonly TextView label;
    private readonly DecelerateInterpolator enterInterpolator = new(2.0f);
    private ValueAnimator? colorAnimator;

    private LyricRow? row;
    private VerseVisualState currentState = VerseVisualState.Future;
    private NativeColor displayedColor = FutureDimInk;
    private bool currentDim = true;
    private bool bound;

    public LyricVerseRowView(Context context, Action<LyricRow> tapRow) : base(context)
    {
        density = context.Resources!.DisplayMetrics!.Density;
        LayoutParameters = new RecyclerView.LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent);
        SetMinimumHeight((int)Math.Ceiling(44f * density));
        SetPadding((int)Math.Round(2f * density), (int)Math.Round(10f * density), (int)Math.Round(6f * density), (int)Math.Round(10f * density));
        SetClipChildren(false);
        SetClipToPadding(false);
        Clickable = true;
        Focusable = true;
        ImportantForAccessibility = ImportantForAccessibility.Yes;

        var mask = new GradientDrawable();
        mask.SetShape(ShapeType.Rectangle);
        mask.SetCornerRadius(12f * density);
        mask.SetColor(NativeColor.White);
        Background = new RippleDrawable(ColorStateList.ValueOf(NativeColor.Argb(44, 37, 232, 164)), null, mask);

        accentBar = new GlowAccentBar(context, density)
        {
            Alpha = 0f,
            ScaleY = 0.25f
        };
        var barParams = new LayoutParams((int)Math.Round(14f * density), ViewGroup.LayoutParams.MatchParent)
        {
            Gravity = GravityFlags.Start | GravityFlags.FillVertical
        };
        AddView(accentBar, barParams);

        label = new TextView(context)
        {
            Typeface = Typeface.DefaultBold
        };
        label.SetIncludeFontPadding(false);
        label.SetLineSpacing(0f, 1.18f);
        label.SetTextSize(ComplexUnitType.Sp, 17f);
        label.SetTextColor(FutureDimInk);
        var textParams = new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent)
        {
            LeftMargin = (int)Math.Round(18f * density),
            Gravity = GravityFlags.CenterVertical
        };
        AddView(label, textParams);

        Click += (_, _) => { if (row is { } item) tapRow(item); };
    }

    public void Bind(LyricRow value, VerseVisualState state, bool dimInactive)
    {
        row = value;
        label.Text = value.Text;
        bound = false;
        ApplyVisualState(state, dimInactive, animate: false);
        bound = true;
    }

    public void Unbind()
    {
        colorAnimator?.Cancel();
        colorAnimator = null;
        accentBar.Animate()?.Cancel();
        label.Animate()?.Cancel();
        row = null;
        bound = false;
    }

    public void ApplyVisualState(VerseVisualState state, bool dimInactive, bool animate)
    {
        if (bound && state == currentState && dimInactive == currentDim) return;

        bool becomingActive = state == VerseVisualState.Active && currentState != VerseVisualState.Active;
        bool leavingActive = state != VerseVisualState.Active && currentState == VerseVisualState.Active;
        currentState = state;
        currentDim = dimInactive;

        colorAnimator?.Cancel();
        colorAnimator = null;
        accentBar.Animate()?.Cancel();
        label.Animate()?.Cancel();

        NativeColor targetColor = state == VerseVisualState.Active
            ? ActiveInk
            : ResolveInactiveColor(state, dimInactive);

        if (state == VerseVisualState.Active)
        {
            label.SetTextSize(ComplexUnitType.Sp, 22f);
            label.SetShadowLayer(12f * density, 0f, 0f, ActiveGlow);
            label.PivotX = 0f;

            if (animate && becomingActive)
            {
                AnimateTextColor(displayedColor, targetColor, 280);
                label.TranslationX = -4f * density;
                label.ScaleX = 0.96f;
                label.ScaleY = 0.96f;
                label.Animate()?
                    .TranslationX(0f)
                    .ScaleX(1f)
                    .ScaleY(1f)
                    .SetDuration(280)
                    .SetInterpolator(enterInterpolator)
                    .Start();

                accentBar.Alpha = 0f;
                accentBar.ScaleY = 0.15f;
                accentBar.Animate()?
                    .Alpha(1f)
                    .ScaleY(1f)
                    .SetDuration(280)
                    .SetInterpolator(enterInterpolator)
                    .Start();
            }
            else
            {
                displayedColor = targetColor;
                label.SetTextColor(targetColor);
                label.TranslationX = 0f;
                label.ScaleX = 1f;
                label.ScaleY = 1f;
                accentBar.Alpha = 1f;
                accentBar.ScaleY = 1f;
            }
            return;
        }

        label.SetTextSize(ComplexUnitType.Sp, 17f);
        label.SetShadowLayer(0f, 0f, 0f, NativeColor.Transparent);
        label.TranslationX = 0f;
        label.ScaleX = 1f;
        label.ScaleY = 1f;

        if (animate && (leavingActive || displayedColor != targetColor))
        {
            AnimateTextColor(displayedColor, targetColor, 260);
        }
        else
        {
            displayedColor = targetColor;
            label.SetTextColor(targetColor);
        }

        if (animate && accentBar.Alpha > 0.01f)
        {
            accentBar.Animate()?.Alpha(0f).ScaleY(0.15f).SetDuration(220).SetInterpolator(enterInterpolator).Start();
        }
        else
        {
            accentBar.Alpha = 0f;
            accentBar.ScaleY = 0.15f;
        }
    }

    private void AnimateTextColor(NativeColor from, NativeColor to, long durationMs)
    {
        if (from == to)
        {
            label.SetTextColor(to);
            return;
        }

        var animator = ValueAnimator.OfFloat(0f, 1f)!;
        animator.SetDuration(durationMs);
        animator.SetInterpolator(enterInterpolator);
        animator.Update += (_, e) =>
        {
            float t = (float)e.Animation.AnimatedValue!;
            var blended = NativeColor.Argb(
                (int)(from.A + (to.A - from.A) * t),
                (int)(from.R + (to.R - from.R) * t),
                (int)(from.G + (to.G - from.G) * t),
                (int)(from.B + (to.B - from.B) * t));
            displayedColor = blended;
            label.SetTextColor(blended);
        };
        colorAnimator = animator;
        animator.Start();
    }

    private static NativeColor ResolveInactiveColor(VerseVisualState state, bool dimInactive)
    {
        if (!dimInactive) return UndimmedInk;
        return state switch
        {
            VerseVisualState.Past => PastDimInk,
            VerseVisualState.Next => NextDimInk,
            _ => FutureDimInk
        };
    }

    public override void OnInitializeAccessibilityNodeInfo(AccessibilityNodeInfo? info)
    {
        base.OnInitializeAccessibilityNodeInfo(info);
        if (info is null || row is null) return;
        int sec = Math.Max(0, (int)row.Start.TotalSeconds);
        string stamp = $"{sec / 60}:{sec % 60:00}";
        info.ContentDescription = currentState == VerseVisualState.Active
            ? $"{row.Text}. Verso activo. Pulsa para ir a {stamp}."
            : $"{row.Text}. Pulsa para ir a {stamp}.";
    }

    private sealed class GlowAccentBar : NativeView
    {
        private readonly float density;
        private readonly Paint paint = new(PaintFlags.AntiAlias) { Color = NativeColor.Rgb(37, 232, 164) };
        private readonly RectF barRect = new();

        public GlowAccentBar(Context context, float density) : base(context)
        {
            this.density = density;
            paint.SetShadowLayer(5f * density, 0f, 0f, NativeColor.Argb(135, 37, 232, 164));
        }

        protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
        {
            base.OnSizeChanged(w, h, oldw, oldh);
            float barWidth = 3f * density;
            float left = (w - barWidth) * 0.5f;
            float insetY = Math.Min(3f * density, h * 0.12f);
            barRect.Set(left, insetY, left + barWidth, Math.Max(insetY + barWidth, h - insetY));
        }

        protected override void OnDraw(Canvas canvas)
        {
            float radius = 1.5f * density;
            canvas.DrawRoundRect(barRect, radius, radius, paint);
        }
    }
}
