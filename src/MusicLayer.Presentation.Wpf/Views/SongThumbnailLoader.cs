using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using MusicLayer.Presentation.Wpf.ViewModels;
using MusicLayer.Shared.ViewModels;

namespace MusicLayer.Presentation.Wpf.Views;

/// <summary>
/// Zero-flicker thumbnail binder backed by CoverArtCache:
/// - Never strips covers during fast scroll (mouse wheel or scrollbar).
/// - Skips redundant reloads when the Image is already displaying the same song path.
/// - Never cancels shared background decodes when a virtualized row scrolls out of view;
///   only ignores stale UI assignments via a lightweight version stamp per Image.
/// </summary>
internal sealed class SongThumbnailLoader
{
    private sealed class ImageState
    {
        public string? BoundPath;
        public int Version;
    }

    private static readonly ConditionalWeakTable<Image, ImageState> States = new();

    public bool IsFastScrolling => false;

    public void AttachScrollHost(DependencyObject listControl)
    {
        // Intentionally a no-op: covers stay pinned in RAM via CoverArtCache
        // so scrolling with either the mouse wheel or scrollbar never clears or blinks them.
    }

    public void Unregister(Image image)
    {
        // Advance the version so any stale UI callback won't overwrite a recycled container,
        // without cancelling the shared background decode or wiping the cached bitmap.
        if (States.TryGetValue(image, out var state))
            state.Version++;
    }

    public static void Reset(Image image)
    {
        if (States.TryGetValue(image, out var state))
        {
            state.Version++;
            state.BoundPath = null;
        }
        image.Source = null;
    }

    public async void Refresh(Image image, MainViewModel? model, ImageSource fallback)
    {
        var state = States.GetOrCreateValue(image);

        if (image.DataContext is not SongRow row || model is null)
        {
            state.Version++;
            state.BoundPath = null;
            image.Source = null;
            return;
        }

        string path = row.Song.FilePath;

        // Avoid redundant reloads when Loaded / DataContextChanged fire for the exact same track.
        if (StringComparer.OrdinalIgnoreCase.Equals(state.BoundPath, path) && image.Source is not null)
            return;

        int requestVersion = ++state.Version;
        state.BoundPath = path;

        // Synchronous O(1) RAM cache hit: instant assignment, zero flicker, zero async overhead.
        if (CoverArtCache.TryFind(path, out var instant))
        {
            image.Source = instant ?? fallback;
            return;
        }

        // First-time load (not in RAM yet): show fallback while the shared decode task finishes
        // and populates CoverArtCache without ever being cancelled mid-flight.
        image.Source = fallback;

        try
        {
            var art = await CoverArtCache.GetOrLoadAsync(row.Song, model);
            if (state.Version != requestVersion) return;
            image.Source = art ?? fallback;
        }
        catch (Exception)
        {
            if (state.Version == requestVersion)
                image.Source = fallback;
        }
    }
}
