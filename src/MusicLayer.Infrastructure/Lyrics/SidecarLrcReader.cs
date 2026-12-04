using System.Security.Cryptography;
using System.Text;
using MusicLayer.Application.Abstractions;

namespace MusicLayer.Infrastructure.Lyrics;

public sealed class SidecarLrcReader : ILocalLyricsReader
{
    public static string GetFallbackLrcPath(string audioPath)
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MusicLayer",
            "LocalLyrics");
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(audioPath).ToUpperInvariant())));
        return Path.Combine(dir, $"{hash}.lrc");
    }

    public async Task<string?> ReadAsync(string audioPath, CancellationToken cancellationToken)
    {
        var sidecar = Path.ChangeExtension(audioPath, ".lrc");
        if (await TryReadFileAsync(sidecar, cancellationToken).ConfigureAwait(false) is { } localText)
            return localText;

        var fallback = GetFallbackLrcPath(audioPath);
        return await TryReadFileAsync(fallback, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string?> TryReadFileAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            if (!File.Exists(path)) return null;
            return await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
