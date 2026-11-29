using System.Text.Json;
using MusicLayer.Shared.Library;
using MusicLayer.Domain.Entities;

namespace MusicLayer.Presentation.Maui;

public sealed class MobilePlaylists
{
    // The reserved playlist also keeps favorites in the order they were marked.
    internal static readonly Guid FavoritesId = Guid.Empty;
    private readonly PlaylistCollectionStore store = new(Path.Combine(FileSystem.AppDataDirectory, "playlists.json"));
    private Playlist[] lists = [new(FavoritesId, "Mis favoritas", [])];
    internal IReadOnlyList<Playlist> Lists => lists;
    internal IReadOnlyList<LibraryTrack> Catalog { get; private set; } = [];
    internal event EventHandler? Changed;
    private bool loaded;
    internal string? Error { get; private set; }

    internal void Load()
    {
        if (loaded) return;
        try
        {
            lists = store.Load();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Error = "No se pudieron leer las playlists.";
            return;
        }
        loaded = true;
        Error = null;
    }

    internal void SetCatalog(IReadOnlyList<LibraryTrack> tracks)
    {
        Catalog = tracks;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    internal Playlist Get(Guid id) => lists.First(p => p.Id == id);
    internal bool IsFavorite(string? uri) => uri is not null && Get(FavoritesId).TrackPaths.Contains(uri);

    internal void ToggleFavorite(string uri)
    {
        var favorites = Get(FavoritesId);
        Save(favorites with { TrackPaths = IsFavorite(uri)
            ? favorites.TrackPaths.Where(key => key != uri).ToArray()
            : [.. favorites.TrackPaths, uri] });
    }

    internal void Save(Playlist playlist)
    {
        var next = lists.Any(p => p.Id == playlist.Id)
            ? lists.Select(p => p.Id == playlist.Id ? playlist : p).ToArray()
            : [.. lists, playlist];
        Commit(next);
    }

    internal void Delete(Guid id)
    {
        if (id != FavoritesId) Commit(lists.Where(p => p.Id != id).ToArray());
    }

    private void Commit(Playlist[] next)
    {
        if (!loaded) throw new IOException(Error);
        store.Save(next);
        lists = next;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
