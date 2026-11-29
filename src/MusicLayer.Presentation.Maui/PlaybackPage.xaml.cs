using MusicLayer.Presentation.Maui.Platforms.Android;
using MusicLayer.Shared.Metadata;
using MusicLayer.Domain.Entities;

namespace MusicLayer.Presentation.Maui;

public partial class PlaybackPage : ContentPage
{
    private readonly AndroidPlayback playback;
    private readonly TagLibTrackMetadataReader metadata;
    private readonly IDispatcherTimer clock;
    private LibraryTrack? displayedTrack;
    private CancellationTokenSource? artworkRequest;
    private bool seeking;
    private bool updatingPosition;
    internal event EventHandler? LibraryRequested;
    internal event EventHandler? LyricsRequested;

    public PlaybackPage(AndroidPlayback playback, TagLibTrackMetadataReader metadata, MobilePlaylists collections)
    {
        InitializeComponent();
        this.playback = playback;
        this.metadata = metadata;
        Favorite.Connect(playback, collections);
        clock = Dispatcher.CreateTimer();
        clock.Interval = TimeSpan.FromMilliseconds(250);
        clock.Tick += (_, _) => UpdatePosition();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        playback.Changed += Refresh;
        Refresh(this, EventArgs.Empty);
        clock.Start();
    }

    protected override void OnDisappearing()
    {
        clock.Stop();
        playback.Changed -= Refresh;
        if (artworkRequest is not null)
        {
            artworkRequest.Cancel();
            displayedTrack = null;
        }
        seeking = false;
        base.OnDisappearing();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width <= 32 || ArtworkFrame is null) return;
        double side = Math.Round(Math.Min(280, (width - 32) * .74));
        if (ArtworkFrame.WidthRequest != side)
            ArtworkFrame.WidthRequest = ArtworkFrame.HeightRequest = side;
    }

    private void Refresh(object? sender, EventArgs e)
    {
        var track = playback.Current;
        if (!ReferenceEquals(displayedTrack, track) || TrackTitle.Text is null)
        {
            displayedTrack = track;
            artworkRequest?.Cancel();
            SetArtwork(track?.ArtworkPath);
            if (track?.ContentUri is not null) _ = LoadPlaybackArtworkAsync(track);
            TrackTitle.Text = track?.Title ?? "Sin reproducción";
            Credits.Text = track?.Credits;
            Format.Text = track?.Format;
            AudioInfo.IsVisible = track is not null;
            TechnicalInfo.Text = DescribeAudio(track?.Row.Song.Metadata);
        }
        if (!ReferenceEquals(QueueList.Items, playback.Queue)) QueueList.Items = playback.Queue;
        QueueList.ActiveTrack = track;
        QueueList.IsPlaying = playback.IsPlaying;
        if (playback.Queue.Count == 0) QueuePanel.IsVisible = false;
        UpdateQueueButton();
        Transport.IsEnabled = track is not null;
        PlaybackIndicator.IsVisible = playback.IsPlaying;
        PlaybackHeading.Text = playback.IsPlaying ? "Reproducción activa" : "Reproducción";
        bool playing = playback.CanPause;
        PlayButton.Source = playing ? "transport_pause.png" : "transport_play.png";
        SemanticProperties.SetDescription(PlayButton, playing ? "Pausar" : "Reproducir");
        ShuffleButton.BackgroundColor = Color.FromArgb(playback.Shuffle ? "#14564A" : "#0B1D22");
        SemanticProperties.SetDescription(ShuffleButton, playback.Shuffle ? "Modo aleatorio activado" : "Modo aleatorio desactivado");
        RepeatButton.Source = playback.Repeat switch { 1 => "repeat.png", 2 => "repeat_one.png", _ => "repeat_off.png" };
        RepeatButton.BackgroundColor = Color.FromArgb(playback.Repeat > 0 ? "#14564A" : "#0B1D22");
        SemanticProperties.SetDescription(RepeatButton, playback.Repeat switch
        {
            1 => "Repetir cola", 2 => "Repetir canción", _ => "Repetición desactivada"
        });
        Status.Text = playback.Error ?? (playback.IsPreparing ? "Cargando canción…" : null);
        Status.IsVisible = Status.Text is not null;
        UpdatePosition();
    }

    private static string DescribeAudio(TrackMetadata? metadata)
    {
        List<string> details = [];
        if (metadata?.AudioSampleRate is > 0 and var rate) details.Add($"{rate / 1000d:0.#} kHz");
        if (metadata?.AudioBitrate is > 0 and var bitrate) details.Add($"{bitrate} kbps");
        return string.Join(" · ", details);
    }

    private async Task LoadPlaybackArtworkAsync(LibraryTrack track)
    {
        var request = new CancellationTokenSource();
        artworkRequest = request;
        var token = request.Token;
        try
        {
            var path = await Task.Run(() => CoverThumbnail.GetPlaybackArtworkAsync(track, metadata, token), token);
            if (!token.IsCancellationRequested && ReferenceEquals(track, displayedTrack) && path is not null)
                SetArtwork(path);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(artworkRequest, request)) artworkRequest = null;
            request.Dispose();
        }
    }

    private void SetArtwork(string? path)
    {
        Artwork.Margin = path is null ? new Thickness(42) : Thickness.Zero;
        Artwork.Source = path ?? "tonic_desktop.png";
    }

    private void UpdatePosition()
    {
        if (seeking) return;
        updatingPosition = true;
        Position.IsEnabled = playback.Duration > 0;
        Position.Maximum = Math.Max(1, playback.Duration);
        Position.Value = Math.Clamp(playback.Position, 0, Position.Maximum);
        Duration.Text = FormatTime(playback.Duration);
        Elapsed.Text = FormatTime(playback.Position);
        updatingPosition = false;
    }

    private static string FormatTime(double milliseconds)
    {
        var time = TimeSpan.FromMilliseconds(milliseconds);
        return $"{(int)time.TotalMinutes}:{time.Seconds:00}";
    }

    private void ToggleQueue(object? sender, EventArgs e)
    {
        QueuePanel.IsVisible = !QueuePanel.IsVisible;
        UpdateQueueButton();
    }

    private void UpdateQueueButton()
    {
        PlayerPanel.IsVisible = !QueuePanel.IsVisible;
        QueueButton.Text = QueuePanel.IsVisible ? "Volver a reproducción" : $"Cola de reproducción · {playback.Queue.Count}";
        QueueButton.IsEnabled = playback.Queue.Count > 0;
    }

    protected override bool OnBackButtonPressed()
    {
        if (!QueuePanel.IsVisible) return base.OnBackButtonPressed();
        ToggleQueue(this, EventArgs.Empty);
        return true;
    }

    private void SelectTrack(object? sender, LibraryTrack track) => playback.PlayQueued(track);

    private void StartSeek(object? sender, EventArgs e) => seeking = true;
    private void CompleteSeek(object? sender, EventArgs e)
    {
        seeking = false;
        playback.Seek((int)Position.Value);
    }

    private void PositionChanged(object? sender, ValueChangedEventArgs e)
    {
        if (updatingPosition || playback is null) return;
        if (seeking) Elapsed.Text = FormatTime(e.NewValue);
        else if (Position.IsEnabled) playback.Seek((int)e.NewValue);
    }

    private void Toggle(object? sender, EventArgs e) => playback.Toggle();
    private void Previous(object? sender, EventArgs e) => playback.Previous();
    private void Next(object? sender, EventArgs e) => playback.Next();
    private void Shuffle(object? sender, EventArgs e) => playback.ToggleShuffle();
    private void Repeat(object? sender, EventArgs e) => playback.CycleRepeat();
    private void ReturnToLibrary(object? sender, EventArgs e) => LibraryRequested?.Invoke(this, e);
    private void OpenLyrics(object? sender, EventArgs e) => LyricsRequested?.Invoke(this, e);
}
