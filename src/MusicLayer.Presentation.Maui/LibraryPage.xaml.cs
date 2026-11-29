using System.Text.Json;
using MusicLayer.Domain.Entities;
using MusicLayer.Presentation.Maui.Platforms.Android;
using MusicLayer.Shared.Library;
using MusicLayer.Shared.Metadata;
using MusicLayer.Shared.ViewModels;

namespace MusicLayer.Presentation.Maui;

public sealed record LibraryTrack(SongRow Row, string? ArtworkPath, string? ContentUri = null)
{
    public string Title { get; } = Row.Song.DisplayName;
    public string Format { get; } = Row.FileFormat;
    public string Duration { get; } = Row.DurationText;
    public string Credits { get; } =
        $"{Row.Song.Metadata?.Artist ?? "Artista desconocido"} · {Row.Song.Metadata?.Album ?? "Álbum desconocido"}";
    public string AccessibilityLabel { get; } =
        $"{Row.Song.DisplayName}, {Row.Song.Metadata?.Artist ?? "Artista desconocido"} · {Row.Song.Metadata?.Album ?? "Álbum desconocido"}, {Row.FileFormat}";

    internal int CachedTextWidth { get; set; } = -1;
    internal string CachedTitle { get; set; } = "";
    internal string CachedCredits { get; set; } = "";
    internal float CachedDurationWidth { get; set; } = -1f;
}

public partial class LibraryPage : ContentPage
{
    private static readonly string[] SortValues = ["Título", "Artista", "Álbum", "Duración", "Orden de carpeta"];
    private static readonly string[] SortLabels = ["Título", "Artista", "Álbum", "Duración", "Importación"];

    private readonly TagLibTrackMetadataReader metadata;
    private readonly AndroidPlayback playback;
    private readonly MobilePlaylists collections;
    private readonly LibraryBrowser library = new();
    private readonly LibraryCatalogStore catalog = new(Path.Combine(FileSystem.AppDataDirectory, "library.json"));
    private IReadOnlyList<LibraryTrack> tracks = [];
    private Task? catalogLoad;
    private bool catalogAvailable;
    private int sortIndex;
    private int stateVersion;

    internal event EventHandler? PlaybackRequested;

    public LibraryPage(TagLibTrackMetadataReader metadata, AndroidPlayback playback, MobilePlaylists collections)
    {
        InitializeComponent();
        this.metadata = metadata;
        this.playback = playback;
        this.collections = collections;
        collections.Load();
        MiniPlayer.Connect(playback, collections);
        UpdateSortButton();
        UpdateFilters();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        collections.Changed += UpdateFavorites;
        UpdateFavorites(this, EventArgs.Empty);
        playback.Changed += UpdatePlayback;
        UpdatePlayback(this, EventArgs.Empty);
        _ = catalogLoad ??= RestoreCatalogAsync();
    }

    protected override void OnDisappearing()
    {
        collections.Changed -= UpdateFavorites;
        playback.Changed -= UpdatePlayback;
        base.OnDisappearing();
    }

    private async Task RestoreCatalogAsync()
    {
        SetControlsEnabled(false);
        SetState("Recuperando biblioteca…", loading: true);
        try
        {
            var saved = await Task.Run(async () => CreateTracks(await catalog.LoadAsync()));
            ReplaceTracks(saved);
            catalogAvailable = true;
            playback.RestoreSession(saved, AudioDocuments.ReadPermissions());
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            SetState("No se pudo recuperar la biblioteca", "Puedes volver a importar tus archivos.",
                error: true, importAction: "Importar canciones");
        }
        finally { SetControlsEnabled(true); }
    }

    private async void ChooseSongs(object? sender, EventArgs e) => await ImportSongsAsync();

    internal async Task ImportSongsAsync()
    {
        await (catalogLoad ??= RestoreCatalogAsync());
        if (!RetryImport.IsEnabled) return;
        SetControlsEnabled(false);
        bool selectionRead = false;
        try
        {
            var activity = Platform.CurrentActivity as MainActivity
                ?? throw new IOException("El selector necesita una ventana activa.");
            var files = await activity.PickAudioAsync();
            if (files is not { Length: > 0 }) return;

            string reading = files.Length == 1 ? "Leyendo 1 archivo." : $"Leyendo {files.Length} archivos.";
            SetState("Importando canciones…", reading, loading: true);
            selectionRead = true;
            var imported = await Task.Run(() => ReadTracksAsync(files));
            if (imported.Count == 0)
            {
                SetState("No se pudo importar música",
                    "Elige archivos MP3, WAV o FLAC que se puedan leer.", error: true, importAction: "Reintentar");
                return;
            }

            var prepared = await Task.Run(() => CreateTracks(imported));
            try { await catalog.SaveAsync(imported); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                SetState("No se pudo guardar la biblioteca", "Se conservó la biblioteca anterior.",
                    error: true, importAction: "Reintentar");
                return;
            }

            ReplaceTracks(prepared);
            catalogAvailable = true;
            int skipped = files.Length - tracks.Count;
            string summary = $"{library.ResultCount} en tu biblioteca.";
            if (skipped > 0)
                summary += skipped == 1 ? " No se pudo importar 1 archivo." : $" No se pudieron importar {skipped} archivos.";

            SetState("Importación completada", summary);
            int successState = stateVersion;
            Dispatcher.DispatchDelayed(TimeSpan.FromSeconds(4), () =>
            {
                if (stateVersion == successState) SetState(null);
            });
        }
        catch (OperationCanceledException)
        {
            if (ImportProgress.IsRunning) RefreshResults();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or PermissionException
                                      or Java.Lang.SecurityException or FeatureNotSupportedException)
        {
            SetState("No se pudo abrir la selección", "Vuelve a elegir los archivos.",
                error: true, importAction: "Reintentar");
        }
        finally
        {
            SetControlsEnabled(true);
            if (catalogAvailable && selectionRead)
                AudioDocuments.KeepOnly(tracks.Select(track => track.ContentUri).Concat(playback.Queue.Select(track => track.ContentUri)));
        }
    }

    private async Task<List<LibraryCatalogTrack>> ReadTracksAsync(string[] files)
    {
        List<LibraryCatalogTrack> result = [];

        foreach (var file in files)
        {
            try
            {
                using var uri = global::Android.Net.Uri.Parse(file);
                if (uri is null) continue;
                string name = AudioDocuments.GetName(uri);
                if (Path.GetExtension(name).ToLowerInvariant() is not (".mp3" or ".wav" or ".flac")) continue;
                await using var source = AudioDocuments.Open(uri);
                var tags = await AudioDocuments.ReadSeekableAsync(source, stream => metadata.ReadSelection(name, stream));
                AudioDocuments.Keep(uri);
                result.Add(new LibraryCatalogTrack(name, tags.Metadata, CoverThumbnail.Save(tags.Cover)) { ContentUri = file });
            }
            catch (Exception error) when (error is TagLib.CorruptFileException or TagLib.UnsupportedFormatException
                                          or IOException or UnauthorizedAccessException or PermissionException
                                          or Java.IO.IOException or Java.Lang.SecurityException)
            {
                // Continue importing the remaining files when one selection cannot be read.
            }
        }

        return result;
    }

    private static LibraryTrack[] CreateTracks(IReadOnlyList<LibraryCatalogTrack> source)
    {
        var tracks = source.Select(CreateTrack).ToArray();
        foreach (var path in tracks.Select(t => t.ArtworkPath).OfType<string>().Distinct().Take(LibraryCoverCache.Capacity))
            LibraryCoverCache.Load(path);
        return tracks;
    }

    internal static LibraryTrack CreateTrack(LibraryCatalogTrack item, int index)
    {
        string key = Path.Combine(FileSystem.AppDataDirectory, "catalog", index.ToString(), Path.GetFileName(item.FileName));
        return new LibraryTrack(new SongRow(new Song(key, item.Metadata), index), CoverThumbnail.GetPath(item.CoverFileName), item.ContentUri);
    }

    private void ReplaceTracks(IReadOnlyList<LibraryTrack> updated)
    {
        tracks = updated;
        library.ReplaceRows(tracks.Select(track => track.Row).ToArray());
        foreach (var track in tracks) track.Row.IsFavorite = collections.IsFavorite(track.ContentUri);
        collections.SetCatalog(tracks);
        UpdateFilters();
        if (!string.IsNullOrEmpty(Search.Text)) Search.Text = "";
        else RefreshResults();
    }

    private void UpdateFavorites(object? sender, EventArgs e)
    {
        foreach (var track in tracks) track.Row.IsFavorite = collections.IsFavorite(track.ContentUri);
        if (library.Section == "Favoritas") RefreshResults();
        else TrackList.RefreshRows();
    }

    private void SetControlsEnabled(bool enabled)
    {
        Header.SetLibraryActionsEnabled(enabled);
        RetryImport.IsEnabled = Search.IsEnabled = ClearSearch.IsEnabled = DismissSearch.IsEnabled = enabled;
        LibraryTools.IsEnabled = enabled;
    }

    private void ToggleSearch(object? sender, EventArgs e)
    {
        if (!SearchPanel.IsVisible)
            OpenSearch();
        else
            CloseSearch(sender, e);
    }

    internal void OpenSearch()
    {
        SearchPanel.IsVisible = true;
        Search.Focus();
    }

    private void CloseSearch(object? sender, EventArgs e)
    {
        SearchPanel.IsVisible = false;
        Search.Unfocus();
        Search.Text = "";
    }

    private void ClearQuery(object? sender, EventArgs e) => Search.Text = "";

    private void SelectSection(object? sender, EventArgs e)
    {
        if (sender is not Button { Text: { } section } || section == library.Section) return;
        library.Section = section;
        UpdateFilters();
        RefreshResults();
    }

    private void UpdateFilters()
    {
        foreach (var button in new[] { SongsFilter, ArtistsFilter, AlbumsFilter, GenresFilter, FavoritesFilter })
        {
            bool selected = button.Text == library.Section;
            button.BackgroundColor = Color.FromArgb(selected ? "#25E8A4" : "#C40B1D22");
            button.BorderColor = Color.FromArgb(selected ? "#25E8A4" : "#292DE2A8");
            button.TextColor = Color.FromArgb(selected ? "#041410" : "#8BA8A5");
            button.FontAttributes = selected ? FontAttributes.Bold : FontAttributes.None;
            button.Shadow = selected
                ? new Shadow { Brush = new SolidColorBrush(Color.FromArgb("#25E8A4")), Offset = new Point(0, 0), Radius = 10, Opacity = 0.35f }
                : null;
            SemanticProperties.SetDescription(button, selected ? $"{button.Text}, seleccionado" : button.Text);
        }

        GroupButton.IsVisible = library.IsGrouped && library.Groups.Count > 0;
        UpdateGroupButton();
    }

    private void UpdateGroupButton()
    {
        string allLabel = library.Section switch
        {
            "Artistas" => "Todos los artistas",
            "Álbumes" => "Todos los álbumes",
            "Géneros" => "Todos los géneros",
            _ => "Todos"
        };
        GroupButton.Text = $"{library.Group ?? allLabel}  ⌄";
    }

    private async void ChooseGroup(object? sender, EventArgs e)
    {
        if (!library.IsGrouped || library.Groups.Count == 0) return;
        string allLabel = library.Section switch
        {
            "Artistas" => "Todos los artistas",
            "Álbumes" => "Todos los álbumes",
            "Géneros" => "Todos los géneros",
            _ => "Todos"
        };
        string[] options = [allLabel, .. library.Groups];
        int index = await TonicDialog.Choose(library.Section, "Cancelar", options);
        if (index < 0 || index >= options.Length) return;
        library.Group = index == 0 ? null : library.Groups[index - 1];
        UpdateGroupButton();
        RefreshResults();
    }

    private void UpdateSortButton() => SortButton.Text = $"{SortLabels[sortIndex]}  ⌄";

    private async void ChooseSort(object? sender, EventArgs e)
    {
        int index = await TonicDialog.Choose("Ordenar por", "Cancelar", SortLabels);
        if ((uint)index >= (uint)SortValues.Length || sortIndex == index) return;
        sortIndex = index;
        library.SortOrder = SortValues[index];
        UpdateSortButton();
        RefreshResults();
    }

    private void PlayAll(object? sender, EventArgs e)
    {
        var available = TrackList.Items.Where(track => track.ContentUri is not null).ToArray();
        if (available.Length == 0) return;
        int index = playback.Shuffle ? Random.Shared.Next(available.Length) : 0;
        PlayTrack(this, available[index]);
    }

    private void ToggleShuffle(object? sender, EventArgs e) => playback.ToggleShuffle();

    private void UpdatePlayback(object? sender, EventArgs e)
    {
        TrackList.ActiveTrack = playback.Current;
        TrackList.IsPlaying = playback.IsPlaying;
        ShuffleButton.BackgroundColor = Color.FromArgb(playback.Shuffle ? "#14564A" : "#B80B1D22");
        ShuffleButton.BorderColor = Color.FromArgb(playback.Shuffle ? "#5925E8A4" : "#292DE2A8");
        SemanticProperties.SetDescription(ShuffleButton, playback.Shuffle ? "Modo aleatorio activado" : "Modo aleatorio desactivado");
    }

    private void PlayTrack(object? sender, LibraryTrack track)
    {
        playback.Play(TrackList.Items, track);
        PlaybackRequested?.Invoke(this, EventArgs.Empty);
    }

    private async void ToggleTrackFavorite(object? sender, LibraryTrack track)
    {
        if (track.ContentUri is not { } uri || collections.Error is not null) return;
        try
        {
            collections.ToggleFavorite(uri);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            await TonicDialog.Alert("Favoritas", "No se pudo guardar el cambio.", "Cerrar");
        }
    }

    private async void OpenTrackOptions(object? sender, LibraryTrack track)
    {
        bool isFav = collections.IsFavorite(track.ContentUri);
        List<string> options = ["Reproducir ahora"];
        if (track.ContentUri is not null && collections.Error is null)
        {
            options.Add(isFav ? "Quitar de favoritas" : "Añadir a favoritas");
            options.Add("Añadir a una playlist…");
        }
        options.Add("Información de la pista");

        var action = await TonicDialog.Actions(track.Title, "Cancelar", options.ToArray());
        if (action == "Reproducir ahora")
        {
            PlayTrack(this, track);
        }
        else if (action is "Añadir a favoritas" or "Quitar de favoritas")
        {
            ToggleTrackFavorite(this, track);
        }
        else if (action == "Añadir a una playlist…" && track.ContentUri is { } uri)
        {
            await AddTrackToPlaylistAsync(track, uri);
        }
        else if (action == "Información de la pista")
        {
            var meta = track.Row.Song.Metadata;
            List<string> lines =
            [
                $"Artista: {meta?.Artist ?? "Artista desconocido"}",
                $"Álbum: {meta?.Album ?? "Álbum desconocido"}",
                $"Formato: {track.Format}",
                $"Duración: {track.Duration}"
            ];
            if (meta?.AudioSampleRate is > 0 and var rate) lines.Add($"Frecuencia: {rate / 1000d:0.#} kHz");
            if (meta?.AudioBitrate is > 0 and var bitrate) lines.Add($"Tasa de bits: {bitrate} kbps");
            await TonicDialog.Alert(track.Title, string.Join("\n", lines), "Cerrar");
        }
    }

    private async Task AddTrackToPlaylistAsync(LibraryTrack track, string uri)
    {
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

    private void OpenPlayback(object? sender, EventArgs e) => PlaybackRequested?.Invoke(this, e);

    private void SearchChanged(object? sender, TextChangedEventArgs e)
    {
        library.SearchText = e.NewTextValue ?? "";
        RefreshResults();
    }

    private void RefreshResults()
    {
        LibrarySummary.Text = library.Summary;
        TrackList.Items = library.Rows.Select(row => tracks[row.Index]).ToArray();
        LibraryTools.IsVisible = tracks.Count > 0;
        bool canPlay = TrackList.Items.Any(track => track.ContentUri is not null);
        PlayAllButton.IsEnabled = canPlay;
        PlayAllFrame.Opacity = canPlay ? 1.0 : 0.45;

        bool filtered = library.Group is not null || !string.IsNullOrWhiteSpace(library.SearchText);
        ResultCount.IsVisible = filtered && library.HasResults;
        ResultCount.Text = library.ResultCount;
        if (tracks.Count == 0)
            SetState("Tu biblioteca está vacía", "Importa canciones en MP3, WAV o FLAC para empezar tu colección.",
                importAction: "Importar canciones");
        else if (!library.HasResults)
            SetState("Sin resultados", "Prueba con otro título, artista o álbum.", canClearSearch: true);
        else
            SetState(null);
    }

    private void SetState(string? title, string? message = null, bool loading = false, bool error = false,
        string? importAction = null, bool canClearSearch = false)
    {
        stateVersion++;
        StateCard.IsVisible = title is not null;
        StateTitle.Text = title;
        StateMessage.Text = message;
        StateMessage.IsVisible = message is not null;
        StateCard.Stroke = Color.FromArgb(error ? "#8F4E47" : "#292DE2A8");
        StateIconFrame.Stroke = Color.FromArgb(error ? "#8F4E47" : "#4D25E8A4");
        StateIconFrame.BackgroundColor = Color.FromArgb(error ? "#301718" : "#0D3B38");
        StateTitle.TextColor = Color.FromArgb(error ? "#FF9D91" : "#F2F8F7");
        StateIcon.IsVisible = !loading;
        StateIcon.Source = canClearSearch ? "search.png" : "folder_open.png";
        ImportProgress.IsRunning = ImportProgress.IsVisible = loading;
        RetryImport.Text = importAction;
        RetryImport.IsVisible = importAction is not null;
        ClearSearch.IsVisible = canClearSearch;
    }
}
