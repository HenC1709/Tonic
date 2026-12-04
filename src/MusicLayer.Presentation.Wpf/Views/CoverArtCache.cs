using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MusicLayer.Domain.Entities;
using MusicLayer.Presentation.Wpf.ViewModels;

namespace MusicLayer.Presentation.Wpf.Views;

/// <summary>
/// High-capacity in-memory LRU + persistent disk JPEG cache for track thumbnails.
/// - Keeps up to 2,048 frozen 120px BitmapSources in RAM (including negative hits for coverless tracks)
///   so scrolling never reloads or drops covers.
/// - Deduplicates in-flight decodes per file path and lets them finish cleanly without premature
///   cancellation when a virtualized row scrolls off-screen.
/// </summary>
internal static class CoverArtCache
{
    public const int Capacity = 2048;
    private const int ThumbnailSize = 120;

    private static readonly object Gate = new();
    private static readonly Dictionary<string, LinkedListNode<(string Key, BitmapSource? Image)>> Entries =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly LinkedList<(string Key, BitmapSource? Image)> Recent = new();
    private static readonly ConcurrentDictionary<string, Task<BitmapSource?>> InFlight =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly SemaphoreSlim DecodeGate = new(4, 4);
    private static int prewarmVersion;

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

            if (Recent.First != node)
            {
                Recent.Remove(node);
                Recent.AddFirst(node);
            }
            image = node.Value.Image;
            return true;
        }
    }

    /// <summary>
    /// Returns the cached thumbnail immediately if in RAM, or joins/starts a shared background decode
    /// that completes into the RAM + disk cache without being cancelled by row recycling.
    /// </summary>
    public static Task<BitmapSource?> GetOrLoadAsync(Song song, MainViewModel model)
    {
        var path = song.FilePath;
        if (string.IsNullOrWhiteSpace(path))
            return Task.FromResult<BitmapSource?>(null);

        if (TryFind(path, out var cached))
            return Task.FromResult(cached);

        return InFlight.GetOrAdd(path, _ => DecodeAndCacheAsync(song, model));
    }

    public static void PrewarmInBackground(IEnumerable<Song> songs, MainViewModel model, int limit = Capacity)
    {
        var batch = songs.Take(limit).ToArray();
        if (batch.Length == 0) return;

        int run = Interlocked.Increment(ref prewarmVersion);
        _ = Task.Run(async () =>
        {
            foreach (var song in batch)
            {
                if (Volatile.Read(ref prewarmVersion) != run) return;
                if (TryFind(song.FilePath, out _)) continue;
                try
                {
                    await GetOrLoadAsync(song, model).ConfigureAwait(false);
                }
                catch
                {
                    // Ignore unreadable embedded covers during background prewarm.
                }
            }
        });
    }

    private static async Task<BitmapSource?> DecodeAndCacheAsync(Song song, MainViewModel model)
    {
        var path = song.FilePath;
        try
        {
            await DecodeGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (TryFind(path, out var existing)) return existing;
                return await Task.Run(() => LoadCore(song, model)).ConfigureAwait(false);
            }
            finally
            {
                DecodeGate.Release();
            }
        }
        catch
        {
            return null;
        }
        finally
        {
            InFlight.TryRemove(path, out _);
        }
    }

    private static BitmapSource? LoadCore(Song song, MainViewModel model)
    {
        var path = song.FilePath;
        if (TryFind(path, out var existing)) return existing;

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
                if (Recent.First != existing)
                {
                    Recent.Remove(existing);
                    Recent.AddFirst(existing);
                }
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
