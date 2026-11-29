using System.Security.Cryptography;
using Android.Graphics;
using MusicLayer.Shared.Metadata;
using Path = System.IO.Path;

namespace MusicLayer.Presentation.Maui.Platforms.Android;

internal static class CoverThumbnail
{
    private const int MaxSize = 120;
    private static string DirectoryPath => Path.Combine(FileSystem.AppDataDirectory, "library-thumbnails-120");
    private static string LegacyCacheDirectory => Path.Combine(FileSystem.CacheDirectory, "library-thumbnails-120");
    private static string OlderCacheDirectory => Path.Combine(FileSystem.CacheDirectory, "library-thumbnails");
    private static string DetailDirectory => Path.Combine(FileSystem.CacheDirectory, "playback-artwork-768");
    private static readonly SemaphoreSlim DetailReader = new(1, 1);

    public static string? GetPath(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        string safeName = Path.GetFileName(fileName);
        string path = Path.Combine(DirectoryPath, safeName);
        if (File.Exists(path)) return path;

        // Migrate any existing thumbnail from cache directories into persistent AppDataDirectory.
        string cached = Path.Combine(LegacyCacheDirectory, safeName);
        if (TryCopyToPersistent(cached, path)) return path;

        string older = Path.Combine(OlderCacheDirectory, safeName);
        if (TryResaveToPersistent(older, safeName)) return path;

        string detail = Path.Combine(DetailDirectory, safeName);
        if (TryResaveToPersistent(detail, safeName)) return path;

        return null;
    }

    public static string? Save(byte[]? data) => Save(data, DirectoryPath, MaxSize, 82);

    public static async Task<string?> RestoreThumbnailAsync(LibraryTrack track, string? preferredFileName,
        TagLibTrackMetadataReader metadata, CancellationToken cancellationToken)
    {
        if (track.ContentUri is not { } contentUri) return null;
        if (GetPath(preferredFileName) is { } existing) return existing;

        try
        {
            using var uri = global::Android.Net.Uri.Parse(contentUri);
            if (uri is null) return null;
            await using var input = AudioDocuments.Open(uri);
            var cover = await AudioDocuments.ReadSeekableAsync(input,
                stream => metadata.ReadSelection(Path.GetFileName(track.Row.Song.FilePath), stream).Cover,
                cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            string? safeName = string.IsNullOrWhiteSpace(preferredFileName) ? null : Path.GetFileName(preferredFileName);
            var saved = Save(cover, DirectoryPath, MaxSize, 82, safeName);
            return saved is null ? null : Path.Combine(DirectoryPath, saved);
        }
        catch (Exception error) when (error is TagLib.CorruptFileException or TagLib.UnsupportedFormatException
                                      or IOException or UnauthorizedAccessException or Java.IO.IOException
                                      or Java.Lang.SecurityException or Java.Lang.IllegalArgumentException)
        {
            return null;
        }
    }

    public static async Task<string?> GetPlaybackArtworkAsync(LibraryTrack track, TagLibTrackMetadataReader metadata,
        CancellationToken cancellationToken)
    {
        if (track.ContentUri is not { } contentUri) return null;
        string? fileName = track.ArtworkPath is { } thumbnail ? Path.GetFileName(thumbnail) : null;
        string? cached = fileName is null ? null : Path.Combine(DetailDirectory, fileName);
        if (cached is not null && File.Exists(cached)) return cached;

        await DetailReader.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (cached is not null && File.Exists(cached)) return cached;
            using var uri = global::Android.Net.Uri.Parse(contentUri);
            if (uri is null) return null;
            await using var input = AudioDocuments.Open(uri);
            var cover = await AudioDocuments.ReadSeekableAsync(input,
                stream => metadata.ReadSelection(Path.GetFileName(track.Row.Song.FilePath), stream).Cover,
                cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            var saved = Save(cover, DetailDirectory, 768, 92, fileName);
            return saved is null ? null : Path.Combine(DetailDirectory, saved);
        }
        catch (Exception error) when (error is TagLib.CorruptFileException or TagLib.UnsupportedFormatException
                                      or IOException or UnauthorizedAccessException or Java.IO.IOException
                                      or Java.Lang.SecurityException or Java.Lang.IllegalArgumentException)
        {
            return null;
        }
        finally { DetailReader.Release(); }
    }

    private static bool TryCopyToPersistent(string source, string destination)
    {
        if (!File.Exists(source)) return false;
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            string temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(source, temp, overwrite: true);
                File.Move(temp, destination, overwrite: true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            return File.Exists(destination);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool TryResaveToPersistent(string source, string fileName)
    {
        if (!File.Exists(source)) return false;
        try
        {
            return Save(File.ReadAllBytes(source), DirectoryPath, MaxSize, 82, fileName) is not null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string? Save(byte[]? data, string directory, int maxSize, int quality, string? existingName = null)
    {
        if (data is not { Length: > 0 }) return null;

        try
        {
            Directory.CreateDirectory(directory);
            string fileName = existingName ?? $"{Convert.ToHexString(SHA256.HashData(data))}.jpg";
            string path = Path.Combine(directory, fileName);
            if (File.Exists(path)) return fileName;

            using var options = new BitmapFactory.Options { InJustDecodeBounds = true };
            BitmapFactory.DecodeByteArray(data, 0, data.Length, options)?.Dispose();
            int largestSide = Math.Max(options.OutWidth, options.OutHeight);
            if (options.OutWidth <= 0 || options.OutHeight <= 0) return null;

            int sample = 1;
            while (largestSide / sample > 2 * maxSize) sample *= 2;
            options.InSampleSize = sample;
            options.InJustDecodeBounds = false;

            using var bitmap = BitmapFactory.DecodeByteArray(data, 0, data.Length, options);
            if (bitmap is null) return null;

            double scale = (double)maxSize / Math.Max(bitmap.Width, bitmap.Height);
            using var resized = scale >= 1 ? null : Bitmap.CreateScaledBitmap(bitmap,
                Math.Max(1, (int)(bitmap.Width * scale)), Math.Max(1, (int)(bitmap.Height * scale)), true);
            using var output = new MemoryStream();
            if (!(resized ?? bitmap).Compress(Bitmap.CompressFormat.Jpeg!, quality, output)) return null;

            string temporaryPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporaryPath, output.ToArray());
                File.Move(temporaryPath, path, overwrite: true);
            }
            finally { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }

            return fileName;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Java.Lang.IllegalArgumentException)
        {
            return null;
        }
    }
}
