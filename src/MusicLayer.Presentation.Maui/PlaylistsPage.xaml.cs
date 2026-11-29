using MusicLayer.Domain.Entities;
using MusicLayer.Presentation.Maui.Platforms.Android;

namespace MusicLayer.Presentation.Maui;

public sealed record PlaylistCard(Guid Id, string Name, string Artwork, string CountLabel);
public sealed record PlaylistEntry(string Uri, LibraryTrack? Track)
{
    public string Title => Track?.Title ?? System.Uri.UnescapeDataString(Uri.Split('/')[^1]).Split('/')[^1];
    public string Credits => Track?.Credits ?? "Fuera de la biblioteca";
}

public partial class PlaylistsPage : ContentPage
{
    private readonly AndroidPlayback playback;
    private readonly MobilePlaylists collections;
    private Guid? selected;
    private PlaylistEntry[] entries = [];
    private LibraryTrack[] candidates = [];
    internal event EventHandler? PlaybackRequested;

    public PlaylistsPage(AndroidPlayback playback, MobilePlaylists collections)
    {
        InitializeComponent();
        this.playback = playback;
        this.collections = collections;
        Mini.Connect(playback, collections);
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        collections.Load();
        collections.Changed += Refresh;
        Refresh(this, EventArgs.Empty);
    }

    protected override void OnDisappearing()
    {
        collections.Changed -= Refresh;
        base.OnDisappearing();
    }

    private void Refresh(object? sender, EventArgs e)
    {
        var catalog = collections.Catalog.DistinctBy(t => t.ContentUri)
            .Where(t => t.ContentUri is not null).ToDictionary(t => t.ContentUri!);
        bool detail = selected.HasValue;
        Cards.IsVisible = !detail;
        Rows.IsVisible = Back.IsVisible = Play.IsVisible = detail;
        Create.IsVisible = !detail && collections.Error is null;
        Edit.IsVisible = detail && selected != MobilePlaylists.FavoritesId;
        AddSong.IsVisible = Edit.IsVisible;
        if (!detail)
        {
            Heading.Text = collections.Error ?? "Tus playlists";
            Cards.ItemsSource = collections.Error is null ? collections.Lists.Select(p =>
            {
                string? cover = p.TrackPaths.Select(uri => catalog.GetValueOrDefault(uri)?.ArtworkPath)
                    .FirstOrDefault(path => path is not null);
                int count = p.TrackPaths.Count;
                return new PlaylistCard(p.Id, p.Name, cover ?? "tonic_desktop.png", count == 1 ? "1 canción" : $"{count} canciones");
            }).ToArray() : null;
            return;
        }

        var playlist = collections.Get(selected!.Value);
        Heading.Text = playlist.Name;
        entries = playlist.TrackPaths.Select(uri => new PlaylistEntry(uri, catalog.GetValueOrDefault(uri))).ToArray();
        Rows.ItemsSource = entries;
        Play.IsEnabled = entries.Any(entry => entry.Track is not null);
        var included = playlist.TrackPaths.ToHashSet(StringComparer.Ordinal);
        candidates = catalog.Values.Where(track => !included.Contains(track.ContentUri!)).OrderBy(t => t.Title).ToArray();
        AddSong.IsEnabled = candidates.Length > 0;
        AddSong.Text = candidates.Length > 0 ? "Añadir canción" : "Sin canciones para añadir";
    }

    private void OpenPlaylist(object? sender, SelectionChangedEventArgs e)
    {
        if (e.CurrentSelection.FirstOrDefault() is not PlaylistCard card) return;
        Cards.SelectedItem = null;
        selected = card.Id;
        Refresh(this, EventArgs.Empty);
    }

    private void ShowOverview(object? sender, EventArgs e)
    {
        selected = null;
        Refresh(this, EventArgs.Empty);
    }

    protected override bool OnBackButtonPressed()
    {
        if (selected is null) return base.OnBackButtonPressed();
        ShowOverview(this, EventArgs.Empty);
        return true;
    }

    private async void CreatePlaylist(object? sender, EventArgs e)
    {
        var name = await TonicDialog.Prompt("Crear playlist", "Nombre de la playlist", "Crear", "Cancelar");
        if (string.IsNullOrWhiteSpace(name)) return;
        var playlist = new Playlist(Guid.NewGuid(), name.Trim(), []);
        if (await WriteAsync(() => collections.Save(playlist)))
        {
            selected = playlist.Id;
            Refresh(this, EventArgs.Empty);
        }
    }

    private async void EditPlaylist(object? sender, EventArgs e)
    {
        if (selected is not Guid id || id == MobilePlaylists.FavoritesId) return;
        var playlist = collections.Get(id);
        var action = await TonicDialog.Actions(playlist.Name, "Cancelar", "Renombrar", "Eliminar playlist");
        if (action == "Renombrar")
        {
            var name = await TonicDialog.Prompt("Renombrar playlist", "Nombre de la playlist", "Guardar", "Cancelar", initialValue: playlist.Name);
            if (!string.IsNullOrWhiteSpace(name)) await WriteAsync(() => collections.Save(collections.Get(id) with { Name = name.Trim() }));
        }
        if (action == "Eliminar playlist" && await TonicDialog.Alert("Eliminar playlist", $"¿Eliminar «{playlist.Name}»?", "Eliminar", "Cancelar"))
        {
            selected = null;
            if (!await WriteAsync(() => collections.Delete(id))) selected = id;
            Refresh(this, EventArgs.Empty);
        }
    }

    private async void AddTrack(object? sender, EventArgs e)
    {
        if (selected is not Guid id || id == MobilePlaylists.FavoritesId) return;
        var available = candidates;
        int index = await TonicDialog.Choose("Añadir canción", "Cancelar", available.Select(t => $"{t.Title} · {t.Credits}").ToArray());
        if ((uint)index >= (uint)available.Length) return;
        var uri = available[index].ContentUri!;
        var playlist = collections.Get(id);
        if (!playlist.TrackPaths.Contains(uri))
            await WriteAsync(() => collections.Save(playlist with { TrackPaths = [.. playlist.TrackPaths, uri] }));
    }

    private async void SelectTrack(object? sender, SelectionChangedEventArgs e)
    {
        if (selected is not Guid id || e.CurrentSelection.FirstOrDefault() is not PlaylistEntry entry) return;
        Rows.SelectedItem = null;
        var paths = collections.Get(id).TrackPaths.ToList();
        int index = paths.IndexOf(entry.Uri);
        List<string> options = [];
        if (entry.Track is not null) options.Add("Reproducir");
        if (index > 0) options.Add("Subir");
        if (index + 1 < paths.Count) options.Add("Bajar");
        options.Add("Quitar de la lista");
        var action = await TonicDialog.Actions(entry.Title, "Cancelar", options.ToArray());
        if (action == "Reproducir" && entry.Track is not null) { StartPlayback(entry.Track); return; }

        var playlist = collections.Get(id);
        paths = playlist.TrackPaths.ToList();
        index = paths.IndexOf(entry.Uri);
        if (index < 0) return;
        switch (action)
        {
            case "Subir" when index > 0: (paths[index - 1], paths[index]) = (paths[index], paths[index - 1]); break;
            case "Bajar" when index + 1 < paths.Count: (paths[index + 1], paths[index]) = (paths[index], paths[index + 1]); break;
            case "Quitar de la lista": paths.RemoveAt(index); break;
            default: return;
        }
        await WriteAsync(() => collections.Save(playlist with { TrackPaths = paths }));
    }

    private async Task<bool> WriteAsync(Action change)
    {
        try { change(); return true; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            await TonicDialog.Alert("Playlists", "No se pudo guardar el cambio.", "Cerrar");
            return false;
        }
    }

    private void PlayList(object? sender, EventArgs e)
    {
        if (entries.FirstOrDefault(entry => entry.Track is not null)?.Track is { } first) StartPlayback(first);
    }

    private void StartPlayback(LibraryTrack track)
    {
        playback.Play(entries.Select(entry => entry.Track).OfType<LibraryTrack>().ToArray(), track);
        OpenPlayback(this, EventArgs.Empty);
    }

    private void OpenPlayback(object? sender, EventArgs e) => PlaybackRequested?.Invoke(this, e);
}
