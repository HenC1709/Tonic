using MusicLayer.Shared.ViewModels;

namespace MusicLayer.Presentation.Maui;

public sealed class LyricsVerseList : View
{
    public event EventHandler<LyricRow>? VerseTapped;
    public event EventHandler<bool>? ManualScrollChanged;

    internal void Tap(LyricRow row) => VerseTapped?.Invoke(this, row);
    internal void SetManualScrolling(bool manual) => ManualScrollChanged?.Invoke(this, manual);
    internal void JumpToActive(bool immediate = false) => Handler?.Invoke(nameof(JumpToActive), immediate);

    public static readonly BindableProperty RowsProperty = BindableProperty.Create(
        nameof(Rows), typeof(IReadOnlyList<LyricRow>), typeof(LyricsVerseList), Array.Empty<LyricRow>());

    public IReadOnlyList<LyricRow> Rows
    {
        get => (IReadOnlyList<LyricRow>)GetValue(RowsProperty);
        set => SetValue(RowsProperty, value);
    }

    public static readonly BindableProperty ActiveLineIndexProperty = BindableProperty.Create(
        nameof(ActiveLineIndex), typeof(int), typeof(LyricsVerseList), -1);

    public int ActiveLineIndex
    {
        get => (int)GetValue(ActiveLineIndexProperty);
        set => SetValue(ActiveLineIndexProperty, value);
    }

    public static readonly BindableProperty DimInactiveProperty = BindableProperty.Create(
        nameof(DimInactive), typeof(bool), typeof(LyricsVerseList), true);

    public bool DimInactive
    {
        get => (bool)GetValue(DimInactiveProperty);
        set => SetValue(DimInactiveProperty, value);
    }

    public static readonly BindableProperty FollowActiveProperty = BindableProperty.Create(
        nameof(FollowActive), typeof(bool), typeof(LyricsVerseList), true);

    public bool FollowActive
    {
        get => (bool)GetValue(FollowActiveProperty);
        set => SetValue(FollowActiveProperty, value);
    }
}
