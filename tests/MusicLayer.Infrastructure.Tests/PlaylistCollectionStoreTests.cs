using System.Text.Json;
using MusicLayer.Domain.Entities;
using MusicLayer.Shared.Library;
using Xunit;

namespace MusicLayer.Infrastructure.Tests;

public sealed class PlaylistCollectionStoreTests
{
    [Fact]
    public void RestoresFavoritesAndPlaylistOrderAcrossSessions()
    {
        var folder = Directory.CreateTempSubdirectory("tonic-playlists-");
        try
        {
            string path = Path.Combine(folder.FullName, "playlists.json");
            var store = new PlaylistCollectionStore(path);
            var favorites = Assert.Single(store.Load());
            string first = "content://music/document/A";
            string second = "content://music/document/a";
            var mix = new Playlist(Guid.NewGuid(), "Mezcla", [second, first]);
            store.Save([favorites with { TrackPaths = [first] }, mix]);
            var restored = new PlaylistCollectionStore(path).Load();
            Assert.Equal(first, Assert.Single(restored[0].TrackPaths));
            Assert.Equal(mix.Id, restored[1].Id);
            Assert.Equal(mix.TrackPaths.ToArray(), restored[1].TrackPaths.ToArray());
            store.Save([favorites]);
            Assert.Empty(Assert.Single(new PlaylistCollectionStore(path).Load()).TrackPaths);
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public void InvalidSavedCollectionIsReportedAndPreserved()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "[]");
            Assert.Throws<JsonException>(() => new PlaylistCollectionStore(path).Load());
            Assert.Equal("[]", File.ReadAllText(path));
        }
        finally { File.Delete(path); }
    }
}
