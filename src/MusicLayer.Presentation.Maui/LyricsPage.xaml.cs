using System.ComponentModel;
using MusicLayer.Application.Abstractions;
using MusicLayer.Application.UseCases.Lyrics;
using MusicLayer.Presentation.Maui.Platforms.Android;
using MusicLayer.Shared.ViewModels;

namespace MusicLayer.Presentation.Maui;

public partial class LyricsPage : ContentPage
{
    private readonly AndroidPlayback playback;
    private readonly LocalLrcStore local;
    private readonly LyricsViewModel model;
    private readonly IDispatcherTimer clock;
    private LibraryTrack? displayedTrack;
    private int shownSecond = -1;
    private bool importing;
    private bool realtime;
    private bool followLyrics;

    internal event EventHandler? PlaybackRequested;
    internal event EventHandler? SearchRequested;
    internal event EventHandler? ImportRequested;

    public LyricsPage(AndroidPlayback playback, LoadTrackLyrics loadLyrics, LocalLrcStore local, MobilePlaylists collections)
    {
        InitializeComponent();
        this.playback = playback;
        this.local = local;
        model = new LyricsViewModel(loadLyrics, time =>
        {
            playback.Seek((int)Math.Clamp(time.TotalMilliseconds, 0, playback.Duration), precise: true);
            return Task.CompletedTask;
        });
        BindingContext = model;
        MiniPlayer.Connect(playback, collections);
        clock = Dispatcher.CreateTimer();
        clock.Interval = TimeSpan.FromMilliseconds(160);
        clock.Tick += (_, _) => UpdateLyricsPosition();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        realtime = MobileSettings.RealtimeLyrics;
        followLyrics = MobileSettings.FollowLyrics;
        VerseList.DimInactive = MobileSettings.DimLyrics;
        VerseList.FollowActive = followLyrics;
        model.PropertyChanged += OnLyricsChanged;
        playback.PositionSeeked += ResetFollow;
        playback.Changed += RefreshTrack;
        SetTrack(playback.Current);
        model.IsOpen = true;
        SyncViewState();
        UpdateLyricsPosition();
        clock.Start();
    }

    protected override void OnDisappearing()
    {
        clock.Stop();
        playback.PositionSeeked -= ResetFollow;
        playback.Changed -= RefreshTrack;
        model.PropertyChanged -= OnLyricsChanged;
        model.IsOpen = false;
        ResumeFollowButton.IsVisible = false;
        base.OnDisappearing();
    }

    private void RefreshTrack(object? sender, EventArgs e)
    {
        if (!ReferenceEquals(displayedTrack, playback.Current))
            SetTrack(playback.Current);
        UpdateLyricsPosition();
    }

    private void SetTrack(LibraryTrack? track)
    {
        displayedTrack = track;
        shownSecond = -1;
        ResumeFollowButton.IsVisible = false;
        TrackCard.IsVisible = track is not null;
        Cover.Source = track?.ArtworkPath ?? "sixteenth_notes.png";
        TrackTitle.Text = track?.Title;
        Credits.Text = track?.Credits;
        model.ChangeTrack(track?.Row.Song, track?.ContentUri);
        SyncViewState();
    }

    private void UpdateLyricsPosition()
    {
        if (displayedTrack is null) return;

        int elapsed = playback.Position;
        int duration = playback.Duration;
        if (duration > 0)
            model.ObserveProgress(new PlaybackProgress(TimeSpan.FromMilliseconds(elapsed), TimeSpan.FromMilliseconds(duration)));
        else if (!playback.IsPreparing)
            model.ObserveProgress(null);

        if (!VerseList.IsVisible) return;

        int second = Math.Max(0, elapsed / 1000);
        if (second != shownSecond)
        {
            shownSecond = second;
            ReadingHint.Text = $"Pulsa una línea para avanzar la reproducción ({second / 60}:{second % 60:00})";
        }
    }

    private void ResetFollow(object? sender, EventArgs e)
    {
        ResumeFollowButton.IsVisible = false;
        if (VerseList.IsVisible)
            VerseList.JumpToActive(immediate: false);
    }

    private void OnManualScrollChanged(object? sender, bool manual)
    {
        ResumeFollowButton.IsVisible = manual && followLyrics && VerseList.IsVisible && model.ActiveLineIndex >= 0;
    }

    private void ResumeFollow(object? sender, EventArgs e)
    {
        ResumeFollowButton.IsVisible = false;
        VerseList.JumpToActive(immediate: false);
    }

    private async void SeekToVerse(object? sender, LyricRow row)
    {
        ResumeFollowButton.IsVisible = false;
        await model.SeekToLineAsync(row);
        UpdateLyricsPosition();
        VerseList.JumpToActive(immediate: false);
    }

    private void StylePlainLyricsScroll(object? sender, EventArgs e)
    {
        if (sender is not VisualElement { Handler.PlatformView: global::Android.Views.View view }) return;
        float density = view.Resources?.DisplayMetrics?.Density ?? 1f;
        int width = Math.Max(1, (int)Math.Round(2 * density));
        var thumb = new global::Android.Graphics.Drawables.GradientDrawable();
        thumb.SetColor(global::Android.Graphics.Color.Argb(170, 37, 232, 164));
        thumb.SetSize(width, width);
        thumb.SetCornerRadius(width / 2f);
        view.VerticalScrollbarThumbDrawable = thumb;
        view.ScrollBarSize = width;
        view.VerticalFadingEdgeEnabled = true;
        view.SetFadingEdgeLength((int)Math.Round(36 * density));
    }

    private void OnLyricsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LyricsViewModel.Status) or nameof(LyricsViewModel.CanRetry) or nameof(LyricsViewModel.Rows))
            SyncViewState();
    }

    private void SyncViewState()
    {
        var kind = model.DocumentKind;
        bool synchronized = kind == LyricsDocumentKind.Synchronized;
        bool plain = kind == LyricsDocumentKind.Plain;
        bool loading = displayedTrack is not null && kind is null;

        VerseList.IsVisible = ReadingHint.IsVisible = synchronized && realtime;
        if (!VerseList.IsVisible)
            ResumeFollowButton.IsVisible = false;

        PlainLyrics.IsVisible = plain || (synchronized && !realtime);
        PlainBody.Text = synchronized && !realtime
            ? string.Join("\n", model.Rows.Where(row => !string.IsNullOrWhiteSpace(row.Text)).Select(row => row.Text))
            : model.PlainText;

        StatePanel.IsVisible = !synchronized && !plain;
        Loading.IsVisible = Loading.IsRunning = loading;
        StateIcon.IsVisible = !loading;

        Mode.Text = kind switch
        {
            LyricsDocumentKind.Synchronized => realtime ? "SÍNCRONAS" : "LECTURA",
            LyricsDocumentKind.Plain => "SIN TIEMPOS",
            LyricsDocumentKind.Instrumental => "INSTRUMENTAL",
            null => "BUSCANDO",
            _ => "SIN LETRA"
        };

        SourceLabel.Text = model.UsesLocalFile ? "LRC local" : "LRCLIB • LRC";

        StateMessage.Text = kind switch
        {
            LyricsDocumentKind.Instrumental => "Esta pista está marcada como instrumental.",
            LyricsDocumentKind.TemporarilyUnavailable => "No se pudo consultar LRCLIB. Reintenta o añade un archivo .lrc.",
            LyricsDocumentKind.NotFound => "No se encontró una letra para esta canción. Puedes buscarla en línea o añadirla manualmente.",
            _ when loading => "Buscando un archivo LRC o una coincidencia en LRCLIB.",
            _ when displayedTrack is null => "Elige una canción en tu biblioteca para seguir la letra sincronizada aquí.",
            _ => ""
        };

        StateMessage.IsVisible = StateMessage.Text.Length > 0;
        Retry.IsVisible = model.CanRetry;
        Retry.Text = kind == LyricsDocumentKind.TemporarilyUnavailable ? "Reintentar" : "Buscar letra";
        AddLrc.IsVisible = displayedTrack?.ContentUri is not null && !loading;
        StateActions.IsVisible = Retry.IsVisible || AddLrc.IsVisible;
    }

    private async void RetryLookup(object? sender, EventArgs e) => await model.RetryAsync();

    private async void OpenLyricsOptions(object? sender, EventArgs e)
    {
        if (displayedTrack is not { ContentUri: not null } track || importing) return;

        List<string> options = ["Añadir archivo .lrc"];
        if (model.UsesLocalFile) options.Add("Quitar archivo .lrc local");
        if (model.CanRetry) options.Add("Buscar letra en línea");

        var result = await TonicDialog.Actions("Opciones de letra", "Cancelar", options.ToArray());
        if (result == "Añadir archivo .lrc")
        {
            await ImportLrcAsync(track);
        }
        else if (result == "Quitar archivo .lrc local")
        {
            local.Remove(track.ContentUri);
            if (model.IsOpen && ReferenceEquals(playback.Current, track))
            {
                SetTrack(track);
                UpdateLyricsPosition();
            }
        }
        else if (result == "Buscar letra en línea")
        {
            await model.RetryAsync();
        }
    }

    private async void AddLyrics(object? sender, EventArgs e) => await ImportLrcAsync(displayedTrack);

    private async Task ImportLrcAsync(LibraryTrack? track)
    {
        if (importing || track?.ContentUri is not { } key) return;
        importing = true;
        try
        {
            var activity = Platform.CurrentActivity as MainActivity
                ?? throw new IOException("No hay un selector disponible.");
            if (await activity.PickLrcAsync() is not { } file) return;
            await Task.Run(() => local.ImportAsync(key, file));
            if (model.IsOpen && ReferenceEquals(playback.Current, track))
            {
                SetTrack(track);
                UpdateLyricsPosition();
            }
        }
        catch (OperationCanceledException) { }
        catch (InvalidDataException error)
        {
            if (model.IsOpen) await TonicDialog.Alert("No se pudo añadir la letra", error.Message, "Aceptar");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or
                                      Java.IO.IOException or Java.Lang.SecurityException)
        {
            if (model.IsOpen)
                await TonicDialog.Alert("No se pudo añadir la letra", "Vuelve a elegir un archivo .lrc que se pueda leer.", "Aceptar");
        }
        finally { importing = false; }
    }

    private void OpenPlayback(object? sender, EventArgs e) => PlaybackRequested?.Invoke(this, e);
    private void SearchLibrary(object? sender, EventArgs e) => SearchRequested?.Invoke(this, e);
    private void ImportMusic(object? sender, EventArgs e) => ImportRequested?.Invoke(this, e);
}
