using System.Text.Json.Serialization;

namespace MusicLayer.Shared.Library;

public sealed record PlaybackBookmark(LibraryCatalogTrack[] Queue, string ActiveUri, int Position, bool Shuffle, int Repeat)
{
    public PlaybackBookmark? WithReadAccess(IReadOnlySet<string> permissions)
    {
        var available = (Queue ?? []).Where(track => track?.ContentUri is { } uri &&
            !string.IsNullOrWhiteSpace(track.FileName) && permissions.Contains(uri)).ToArray();
        if (available.Length == 0) return null;
        bool resume = available.Any(track => track.ContentUri == ActiveUri);
        return this with
        {
            Queue = available,
            ActiveUri = resume ? ActiveUri : available[0].ContentUri!,
            Position = resume ? Math.Max(0, Position) : 0,
            Repeat = Math.Clamp(Repeat, 0, 2)
        };
    }
}

[JsonSerializable(typeof(PlaybackBookmark))]
public partial class PlaybackBookmarkJsonContext : JsonSerializerContext { }
