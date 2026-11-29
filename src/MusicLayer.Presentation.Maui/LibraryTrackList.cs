namespace MusicLayer.Presentation.Maui;

public sealed class LibraryTrackList : View
{
    public event EventHandler<LibraryTrack>? TrackTapped;
    public event EventHandler<LibraryTrack>? FavoriteTapped;
    public event EventHandler<LibraryTrack>? OptionsTapped;

    internal void Tap(LibraryTrack track) => TrackTapped?.Invoke(this, track);
    internal void TapFavorite(LibraryTrack track) => FavoriteTapped?.Invoke(this, track);
    internal void TapOptions(LibraryTrack track) => OptionsTapped?.Invoke(this, track);
    internal void RefreshRows() => Handler?.Invoke(nameof(RefreshRows));

    public static readonly BindableProperty ItemsProperty = BindableProperty.Create(
        nameof(Items), typeof(IReadOnlyList<LibraryTrack>), typeof(LibraryTrackList), Array.Empty<LibraryTrack>());

    public IReadOnlyList<LibraryTrack> Items
    {
        get => (IReadOnlyList<LibraryTrack>)GetValue(ItemsProperty);
        set => SetValue(ItemsProperty, value);
    }

    public static readonly BindableProperty ActiveTrackProperty = BindableProperty.Create(
        nameof(ActiveTrack), typeof(LibraryTrack), typeof(LibraryTrackList));

    public LibraryTrack? ActiveTrack
    {
        get => (LibraryTrack?)GetValue(ActiveTrackProperty);
        set => SetValue(ActiveTrackProperty, value);
    }

    public static readonly BindableProperty IsPlayingProperty = BindableProperty.Create(
        nameof(IsPlaying), typeof(bool), typeof(LibraryTrackList), false);

    public bool IsPlaying
    {
        get => (bool)GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }

    public static readonly BindableProperty ShowRowActionsProperty = BindableProperty.Create(
        nameof(ShowRowActions), typeof(bool), typeof(LibraryTrackList), false);

    public bool ShowRowActions
    {
        get => (bool)GetValue(ShowRowActionsProperty);
        set => SetValue(ShowRowActionsProperty, value);
    }
}
