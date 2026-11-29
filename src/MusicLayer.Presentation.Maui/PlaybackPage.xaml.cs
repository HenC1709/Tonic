using Microsoft.Maui.Controls.Shapes;
using MusicLayer.Domain.Entities;
using MusicLayer.Presentation.Maui.Platforms.Android;
using MusicLayer.Shared.Metadata;

namespace MusicLayer.Presentation.Maui;

public partial class PlaybackPage : ContentPage
{
    private readonly AndroidPlayback playback;
    private readonly TagLibTrackMetadataReader metadata;
    private readonly MobilePlaylists collections;
    private readonly IDispatcherTimer clock;
    private LibraryTrack? displayedTrack;
    private IReadOnlyList<LibraryTrack>? renderedQueue;
    private LibraryTrack? renderedUpNextCurrent;
    private CancellationTokenSource? artworkRequest;
    private bool seeking;
    private bool updatingPosition;

    internal event EventHandler? LibraryRequested;
    internal event EventHandler? LyricsRequested;
    internal event EventHandler? SearchRequested;
    internal event EventHandler? ImportRequested;

    public PlaybackPage(AndroidPlayback playback, TagLibTrackMetadataReader metadata, MobilePlaylists collections)
    {
        InitializeComponent();
        this.playback = playback;
        this.metadata = metadata;
        this.collections = collections;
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
        Spectrum.IsPlaying = false;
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
        double side = Math.Round(Math.Min(268, (width - 32) * 0.72));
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
            if (track is not null)
            {
                var meta = track.Row.Song.Metadata;
                ArtistSpan.Text = meta?.Artist ?? "Artista desconocido";
                BulletSpan.Text = " • ";
                AlbumSpan.Text = meta?.Album ?? "Álbum desconocido";
                CreditsLabel.IsVisible = true;
                bool lossless = track.Format is "FLAC" or "WAV";
                QualityBadge.Text = lossless ? "LOSSLESS" : track.Format;
                TechnicalInfo.Text = DescribeAudio(track.Format, meta);
                AudioInfo.IsVisible = true;
            }
            else
            {
                ArtistSpan.Text = "Elige una canción en tu biblioteca";
                BulletSpan.Text = "";
                AlbumSpan.Text = "";
                CreditsLabel.IsVisible = true;
                AudioInfo.IsVisible = false;
            }
        }

        if (!ReferenceEquals(QueueList.Items, playback.Queue)) QueueList.Items = playback.Queue;
        QueueList.ActiveTrack = track;
        QueueList.IsPlaying = playback.IsPlaying;
        if (playback.Queue.Count == 0 && QueuePanel.IsVisible)
        {
            QueuePanel.IsVisible = false;
            (Shell.Current as AppShell)?.NotifyBackStateChanged();
        }
        UpdateQueueSections(track);

        Transport.IsEnabled = track is not null;
        InfoPill.IsEnabled = track is not null;
        AddPlaylistPill.IsEnabled = track?.ContentUri is not null && collections.Error is null;
        QueuePill.IsEnabled = playback.Queue.Count > 0;
        QueuePill.Text = playback.Queue.Count > 0 ? $"♫  Cola ({playback.Queue.Count})" : "♫  Cola";

        PlaybackIndicator.IsVisible = playback.IsPlaying;
        PlaybackHeading.Text = playback.IsPlaying ? "REPRODUCCIÓN ACTIVA" : "REPRODUCCIÓN";
        Spectrum.IsPlaying = playback.IsPlaying;

        bool playing = playback.CanPause;
        PlayButton.Source = playing ? "transport_pause.png" : "transport_play.png";
        SemanticProperties.SetDescription(PlayButton, playing ? "Pausar" : "Reproducir");

        ShuffleButton.BackgroundColor = Color.FromArgb(playback.Shuffle ? "#2425E8A4" : "#00000000");
        ShuffleButton.BorderColor = Color.FromArgb(playback.Shuffle ? "#5925E8A4" : "#00000000");
        SemanticProperties.SetDescription(ShuffleButton, playback.Shuffle ? "Modo aleatorio activado" : "Modo aleatorio desactivado");

        RepeatButton.Source = playback.Repeat switch { 1 => "repeat.png", 2 => "repeat_one.png", _ => "repeat_off.png" };
        RepeatButton.BackgroundColor = Color.FromArgb(playback.Repeat > 0 ? "#2425E8A4" : "#00000000");
        RepeatButton.BorderColor = Color.FromArgb(playback.Repeat > 0 ? "#5925E8A4" : "#00000000");
        SemanticProperties.SetDescription(RepeatButton, playback.Repeat switch
        {
            1 => "Repetir cola", 2 => "Repetir canción", _ => "Repetición desactivada"
        });

        Status.Text = playback.Error ?? (playback.IsPreparing ? "Cargando canción…" : null);
        Status.IsVisible = Status.Text is not null;
        UpdatePosition();
    }

    private void UpdateQueueSections(LibraryTrack? current)
    {
        PlayerPanel.IsVisible = !QueuePanel.IsVisible;
        int total = playback.Queue.Count;
        string countText = total == 1 ? "1 canción" : $"{total} canciones";
        UpNextCount.Text = countText;
        FullQueueCount.Text = countText;
        UpNextCard.IsVisible = total > 1;

        if (!UpNextCard.IsVisible)
        {
            renderedQueue = null;
            renderedUpNextCurrent = null;
            return;
        }

        if (ReferenceEquals(renderedQueue, playback.Queue) && ReferenceEquals(renderedUpNextCurrent, current))
            return;

        renderedQueue = playback.Queue;
        renderedUpNextCurrent = current;
        UpNextList.Children.Clear();

        int currentIndex = -1;
        for (int i = 0; i < total; i++)
        {
            if (ReferenceEquals(playback.Queue[i], current))
            {
                currentIndex = i;
                break;
            }
        }

        List<LibraryTrack> upcoming = new(4);
        int start = currentIndex >= 0 ? currentIndex + 1 : 0;
        for (int i = start; i < total && upcoming.Count < 4; i++)
            upcoming.Add(playback.Queue[i]);
        for (int i = 0; i < currentIndex && upcoming.Count < 4; i++)
            upcoming.Add(playback.Queue[i]);

        foreach (var item in upcoming)
            UpNextList.Children.Add(CreateUpNextRow(item));
    }

    private View CreateUpNextRow(LibraryTrack item)
    {
        var row = new Grid
        {
            ColumnDefinitions = [new(new GridLength(38)), new(GridLength.Star), new(GridLength.Auto)],
            ColumnSpacing = 10,
            MinimumHeightRequest = 48,
            Padding = new Thickness(4, 4)
        };

        var coverBorder = new Border
        {
            WidthRequest = 38,
            HeightRequest = 38,
            StrokeThickness = 1,
            Stroke = Color.FromArgb("#2625E8A4"),
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            BackgroundColor = Color.FromArgb("#081A1F"),
            VerticalOptions = LayoutOptions.Center,
            Content = new Image
            {
                Source = item.ArtworkPath ?? "sixteenth_notes.png",
                Aspect = Aspect.AspectFill
            }
        };
        row.Add(coverBorder, 0);

        var textStack = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center, InputTransparent = true };
        textStack.Children.Add(new Label
        {
            Text = item.Title,
            TextColor = Color.FromArgb("#F2F8F7"),
            FontSize = 12.5,
            FontAttributes = FontAttributes.Bold,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation
        });
        textStack.Children.Add(new Label
        {
            Text = item.Row.Song.Metadata?.Artist ?? "Artista desconocido",
            TextColor = Color.FromArgb("#8BA8A5"),
            FontSize = 11,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation
        });
        row.Add(textStack, 1);

        row.Add(new Label
        {
            Text = item.Duration,
            TextColor = Color.FromArgb("#8BA8A5"),
            FontSize = 11,
            VerticalOptions = LayoutOptions.Center,
            InputTransparent = true
        }, 2);

        var tapButton = new Button
        {
            BackgroundColor = Colors.Transparent,
            MinimumHeightRequest = 44,
            Padding = 0
        };
        SemanticProperties.SetDescription(tapButton, $"Reproducir {item.Title}");
        tapButton.Clicked += (_, _) => playback.PlayQueued(item);
        Grid.SetColumnSpan(tapButton, 3);
        row.Add(tapButton);

        return row;
    }

    private static string DescribeAudio(string format, TrackMetadata? metadata)
    {
        List<string> details = [];
        if (format is "FLAC" or "WAV") details.Add(format);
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

    internal bool HasOpenBackState => QueuePanel.IsVisible;

    internal bool TryHandleBack()
    {
        if (!QueuePanel.IsVisible) return false;
        ToggleQueue(this, EventArgs.Empty);
        return true;
    }

    private void ToggleQueue(object? sender, EventArgs e)
    {
        if (playback.Queue.Count == 0 && !QueuePanel.IsVisible) return;
        bool openQueue = !QueuePanel.IsVisible;
        QueuePanel.IsVisible = openQueue;
        PlayerPanel.IsVisible = !openQueue;
        VisualElement incoming = openQueue ? QueuePanel : PlayerPanel;
        incoming.CancelAnimations();
        incoming.Opacity = 0.82;
        incoming.TranslationY = openQueue ? 14 : -10;
        _ = Task.WhenAll(
            incoming.FadeToAsync(1, 180, Easing.CubicOut),
            incoming.TranslateToAsync(0, 0, 180, Easing.CubicOut));
        (Shell.Current as AppShell)?.NotifyBackStateChanged();
    }

    private async void ShowTrackInfo(object? sender, EventArgs e)
    {
        if (playback.Current is not { } track) return;
        var meta = track.Row.Song.Metadata;
        List<string> lines =
        [
            $"Artista: {meta?.Artist ?? "Artista desconocido"}",
            $"Álbum: {meta?.Album ?? "Álbum desconocido"}",
            $"Formato: {track.Format}",
            $"Duración: {track.Duration}"
        ];
        if (!string.IsNullOrWhiteSpace(meta?.Genre)) lines.Add($"Género: {meta.Genre}");
        if (meta?.AudioSampleRate is > 0 and var rate) lines.Add($"Frecuencia: {rate / 1000d:0.#} kHz");
        if (meta?.AudioBitrate is > 0 and var bitrate) lines.Add($"Tasa de bits: {bitrate} kbps");
        await TonicDialog.Alert(track.Title, string.Join("\n", lines), "Cerrar");
    }

    private async void AddCurrentToPlaylist(object? sender, EventArgs e)
    {
        if (playback.Current?.ContentUri is not { } uri || collections.Error is not null) return;
        var custom = collections.Lists.Where(p => p.Id != MobilePlaylists.FavoritesId).ToArray();
        string[] choices = [.. custom.Select(p => p.Name), "+ Nueva playlist…"];
        int picked = await TonicDialog.Choose("Añadir a playlist", "Cancelar", choices);
        if (picked < 0) return;

        try
        {
            if (picked == custom.Length)
            {
                var name = await TonicDialog.Prompt("Crear playlist", "Nombre de la playlist", "Crear", "Cancelar");
                if (string.IsNullOrWhiteSpace(name)) return;
                collections.Save(new Playlist(Guid.NewGuid(), name.Trim(), [uri]));
                return;
            }

            var target = custom[picked];
            if (!target.TrackPaths.Contains(uri))
                collections.Save(target with { TrackPaths = [.. target.TrackPaths, uri] });
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            await TonicDialog.Alert("Playlists", "No se pudo guardar el cambio.", "Cerrar");
        }
    }

    private async void SaveQueueAsPlaylist(object? sender, EventArgs e)
    {
        if (collections.Error is not null) return;
        var uris = playback.Queue.Select(t => t.ContentUri).OfType<string>().Distinct(StringComparer.Ordinal).ToArray();
        if (uris.Length == 0) return;

        var name = await TonicDialog.Prompt("Guardar cola como playlist", "Nombre de la playlist", "Guardar", "Cancelar");
        if (string.IsNullOrWhiteSpace(name)) return;

        try
        {
            collections.Save(new Playlist(Guid.NewGuid(), name.Trim(), uris));
            await TonicDialog.Alert("Playlist guardada", $"Se guardó «{name.Trim()}» con {uris.Length} canciones.", "Aceptar");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            await TonicDialog.Alert("Playlists", "No se pudo guardar la playlist.", "Cerrar");
        }
    }

    protected override bool OnBackButtonPressed() => TryHandleBack() || base.OnBackButtonPressed();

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

    private async void Toggle(object? sender, EventArgs e)
    {
        playback.Toggle();
        PlayButton.CancelAnimations();
        await PlayButton.ScaleToAsync(0.90, 75, Easing.CubicOut);
        await PlayButton.ScaleToAsync(1.0, 130, Easing.CubicOut);
    }
    private void Previous(object? sender, EventArgs e) => playback.Previous();
    private void Next(object? sender, EventArgs e) => playback.Next();
    private void Shuffle(object? sender, EventArgs e) => playback.ToggleShuffle();
    private void Repeat(object? sender, EventArgs e) => playback.CycleRepeat();
    private void ReturnToLibrary(object? sender, EventArgs e) => LibraryRequested?.Invoke(this, e);
    private void OpenLyrics(object? sender, EventArgs e) => LyricsRequested?.Invoke(this, e);
    private void SearchLibrary(object? sender, EventArgs e) => SearchRequested?.Invoke(this, e);
    private void ImportMusic(object? sender, EventArgs e) => ImportRequested?.Invoke(this, e);
}
