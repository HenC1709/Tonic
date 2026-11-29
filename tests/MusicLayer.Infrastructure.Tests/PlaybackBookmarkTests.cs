using System.Text.Json;
using MusicLayer.Shared.Library;
using Xunit;

namespace MusicLayer.Infrastructure.Tests;

public sealed class PlaybackBookmarkTests
{
    private static LibraryCatalogTrack Track(string id) => new("música.flac", null, null) { ContentUri = id };

    [Fact]
    public void RestoresAuthorizedQueueInOrderAndPositionAfterRoundTrip()
    {
        var original = new PlaybackBookmark([Track("A"), Track("a"), Track("B")], "B", 43000, true, 2);
        var type = PlaybackBookmarkJsonContext.Default.PlaybackBookmark;
        var loaded = JsonSerializer.Deserialize(JsonSerializer.Serialize(original, type), type)!;
        var result = loaded.WithReadAccess(new HashSet<string> { "a", "B" })!;
        Assert.Equal(new[] { "a", "B" }, result.Queue.Select(t => t.ContentUri));
        Assert.Equal("B", result.ActiveUri);
        Assert.Equal(43000, result.Position);
        Assert.True(result.Shuffle);
        Assert.Equal(2, result.Repeat);
    }

    [Fact]
    public void RevokedActiveDocumentDoesNotTransferItsPositionToAnotherTrack()
    {
        var saved = new PlaybackBookmark([Track("one"), Track("two")], "one", 81000, false, 0);
        var result = saved.WithReadAccess(new HashSet<string> { "two" })!;
        Assert.Equal("two", result.ActiveUri);
        Assert.Equal(0, result.Position);
        Assert.Null(saved.WithReadAccess(new HashSet<string>()));
    }
}
