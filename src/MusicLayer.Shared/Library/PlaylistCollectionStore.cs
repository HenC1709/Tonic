using System.Text.Json;
using System.Text.Json.Serialization;
using MusicLayer.Domain.Entities;

namespace MusicLayer.Shared.Library;

[JsonSerializable(typeof(Playlist[]))]
internal partial class PlaylistJsonContext : JsonSerializerContext { }

public sealed class PlaylistCollectionStore(string path)
{
    public Playlist[] Load()
    {
        FileStream input;
        try { input = File.OpenRead(path); }
        catch (FileNotFoundException) { return [new(Guid.Empty, "Mis favoritas", [])]; }

        using (input)
        {
            var lists = JsonSerializer.Deserialize(input, PlaylistJsonContext.Default.PlaylistArray);
            if (lists is null || lists.Any(p => p is null || string.IsNullOrWhiteSpace(p.Name)
                    || p.TrackPaths is null || p.TrackPaths.Any(string.IsNullOrWhiteSpace))
                || lists.Select(p => p.Id).Distinct().Count() != lists.Length || !lists.Any(p => p.Id == Guid.Empty))
                throw new JsonException("El archivo de playlists no contiene una colección válida.");
            return lists;
        }
    }

    public void Save(Playlist[] playlists)
    {
        var temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = File.Create(temporaryPath))
                JsonSerializer.Serialize(output, playlists, PlaylistJsonContext.Default.PlaylistArray);
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally { File.Delete(temporaryPath); }
    }
}
