using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MusicLayer.Domain.Entities;
using MusicLayer.Presentation.Wpf.ViewModels;

namespace MusicLayer.Presentation.Wpf.Views;

/// <summary>
/// Port of MAUI's LibraryCoverCache + CoverThumbnail for WPF:
/// 1) O(1) lock-protected LRU cache of 320 frozen 96px BitmapSource thumbnails in RAM.
/// 2) Negative lookup cache so coverless tracks never re-open TagLib on scroll.
/// 3) Persistent 120px JPEG disk cache in LocalApplicationData\MusicLayer\Thumbnails-120.
/// </summary>
internal static class CoverArtCache
{
    public const int Capacity = 320;
    private const int ThumbnailSize = 120;

    private static readonly object Gate = new();
    private static readonly Dictionary<string, LinkedListNode<(string Key, BitmapSource? Image)>> Entries =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly LinkedList<(string Key, BitmapSource? Image)> Recent = new();
    private static readonly SemaphoreSlim DecodeGate = new(3, 3);

    private static string DiskDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MusicLayer",
        "Thumbnails-120");

    public static bool TryFind(string filePath, out BitmapSource? image)
    {
        lock (Gate)
        {
            if (!Entries.TryGetValue(filePath, out var node))
            {
                image = null;
                return false;
            }

            Recent.Remove(node);
            Recent.AddFirst(node);
            image = node.Value.Image;
            return true;
        }
    }

    public static async Task<BitmapSource?> GetOrLoadAsync(Song song, MainViewModel model, CancellationToken token)
    {
        var path = song.FilePath;
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (TryFind(path, out var cached)) return cached;

        await DecodeGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();
            if (TryFind(path, out cached)) return cached;
            return await Task.Run(() => LoadCore(song, model, token), token).ConfigureAwait(false);
        }
        finally
        {
            DecodeGate.Release();
        }
    }

    public static void PrewarmInBackground(IEnumerable<Song> songs, MainViewModel model, int limit = 64)
    {
        var batch = songs.Take(limit).ToArray();
        if (batch.Length == 0) return;

        _ = Task.Run(async () =>
        {
            foreach (var song in batch)
            {
                if (TryFind(song.FilePath, out _)) continue;
                try
                {
                    await GetOrLoadAsync(song, model, CancellationToken.None).ConfigureAwait(false);
                }
                catch
                {
                    // Ignore unreadable covers during background prewarm.
                }
            }
        });
    }

    private static BitmapSource? LoadCore(Song song, MainViewModel model, CancellationToken token)
    {
        var path = song.FilePath;
        if (TryFind(path, out var existing)) return existing;
        token.ThrowIfCancellationRequested();

        string? diskCacheFile = GetDiskCachePath(path);
        if (diskCacheFile is not null && File.Exists(diskCacheFile))
        {
            var fromDisk = TryDecodeFile(diskCacheFile);
            if (fromDisk is not null)
            {
                Store(path, fromDisk);
                return fromDisk;
            }
        }

        byte[]? rawBytes;
        try
        {
            rawBytes = model.ReadEmbeddedCoverBytes(path);
        }
        catch
        {
            rawBytes = null;
        }

        if (rawBytes is not { Length: > 0 })
        {
            Store(path, null);
            return null;
        }

        token.ThrowIfCancellationRequested();
        var decoded = TryDecodeBytes(rawBytes, ThumbnailSize);
        if (decoded is not null && diskCacheFile is not null)
            TrySaveDiskThumbnail(decoded, diskCacheFile);

        Store(path, decoded);
        return decoded;
    }

    private static void Store(string key, BitmapSource? image)
    {
        lock (Gate)
        {
            if (Entries.TryGetValue(key, out var existing))
            {
                Recent.Remove(existing);
                Recent.AddFirst(existing);
                return;
            }

            Entries[key] = Recent.AddFirst((key, image));
            if (Entries.Count > Capacity && Recent.Last is { } oldest)
            {
                Entries.Remove(oldest.Value.Key);
                Recent.RemoveLast();
            }
        }
    }

    private static string? GetDiskCachePath(string audioPath)
    {
        try
        {
            var info = new FileInfo(audioPath);
            string fingerprint = info.Exists
                ? $"{info.FullName.ToUpperInvariant()}|{info.Length}|{info.LastWriteTimeUtc.Ticks}"
                : audioPath.ToUpperInvariant();
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprint)));
            return Path.Combine(DiskDirectory, $"{hash}.jpg");
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource? TryDecodeFile(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = ThumbnailSize;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private static BitmapSource? TryDecodeBytes(byte[] data, int maxPixelWidth)
    {
        try
        {
            using var stream = new MemoryStream(data, writable: false);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = maxPixelWidth;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    private static void TrySaveDiskThumbnail(BitmapSource bitmap, string destinationPath)
    {
        string tempPath = destinationPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(DiskDirectory);
            double scale = (double)ThumbnailSize / Math.Max(1, Math.Max(bitmap.PixelWidth, bitmap.PixelHeight));
            BitmapSource source = scale < 1.0
                ? new TransformedBitmap(bitmap, new ScaleTransform(scale, scale))
                : bitmap;

            var encoder = new JpegBitmapEncoder { QualityLevel = 84 };
            encoder.Frames.Add(BitmapFrame.Create(source));
            using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                encoder.Save(output);
            }
            File.Move(tempPath, destinationPath, overwrite: true);
        }
        catch
        {
            // Disk cache is best-effort.
        }
        finally
        {
            try { if (File.Exists(tempPath)) File.Delete(tempPath); } catch { }
        }
    }
}
