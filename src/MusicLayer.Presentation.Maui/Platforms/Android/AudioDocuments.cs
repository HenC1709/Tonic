using Android.Content;
using Android.Provider;
using Microsoft.Win32.SafeHandles;
using Uri = Android.Net.Uri;

namespace MusicLayer.Presentation.Maui.Platforms.Android;

internal static class AudioDocuments
{
    private static ContentResolver Resolver => global::Android.App.Application.Context.ContentResolver!;

    internal static HashSet<string> ReadPermissions() =>
        (Resolver.PersistedUriPermissions ?? []).Where(p => p.IsReadPermission)
            .Select(p => p.Uri?.ToString()).OfType<string>().ToHashSet(StringComparer.Ordinal);

    internal static string GetName(Uri uri)
    {
        using var row = Resolver.Query(uri, [IOpenableColumns.DisplayName], null, null, null);
        return row?.MoveToFirst() == true ? Path.GetFileName(row.GetString(0)) ?? "" : "";
    }

    internal static List<string> EnumerateAudioInTree(string treeUriString)
    {
        List<string> results = [];
        using var treeUri = Uri.Parse(treeUriString);
        if (treeUri is null) return results;

        string? rootDocId;
        try { rootDocId = DocumentsContract.GetTreeDocumentId(treeUri); }
        catch (Java.Lang.IllegalArgumentException) { return results; }
        if (string.IsNullOrEmpty(rootDocId)) return results;

        string[] projection =
        [
            DocumentsContract.Document.ColumnDocumentId,
            DocumentsContract.Document.ColumnDisplayName,
            DocumentsContract.Document.ColumnMimeType
        ];

        Queue<string> pending = new();
        HashSet<string> visited = new(StringComparer.Ordinal);
        pending.Enqueue(rootDocId);
        visited.Add(rootDocId);

        while (pending.Count > 0)
        {
            string currentDocId = pending.Dequeue();
            using var childrenUri = DocumentsContract.BuildChildDocumentsUriUsingTree(treeUri, currentDocId);
            if (childrenUri is null) continue;

            try
            {
                using var cursor = Resolver.Query(childrenUri, projection, null, null, null);
                if (cursor is null) continue;
                while (cursor.MoveToNext())
                {
                    string? childId = cursor.GetString(0);
                    string? displayName = cursor.GetString(1);
                    string? mimeType = cursor.GetString(2);
                    if (string.IsNullOrEmpty(childId)) continue;

                    if (string.Equals(mimeType, DocumentsContract.Document.MimeTypeDir, StringComparison.Ordinal))
                    {
                        if (visited.Add(childId))
                            pending.Enqueue(childId);
                        continue;
                    }

                    if (!string.IsNullOrEmpty(displayName) &&
                        Path.GetExtension(displayName).ToLowerInvariant() is ".mp3" or ".wav" or ".flac")
                    {
                        using var docUri = DocumentsContract.BuildDocumentUriUsingTree(treeUri, childId);
                        if (docUri?.ToString() is { Length: > 0 } uriText)
                            results.Add(uriText);
                    }
                }
            }
            catch (Exception error) when (error is Java.Lang.SecurityException or Java.Lang.IllegalArgumentException)
            {
                // Skip unreadable folders and keep scanning the rest of the tree.
            }
        }

        return results;
    }

    internal static bool IsChildOfTree(string? documentUri, string? treeUriString)
    {
        if (string.IsNullOrEmpty(documentUri) || string.IsNullOrEmpty(treeUriString)) return false;
        return documentUri.StartsWith(treeUriString + "/document/", StringComparison.Ordinal);
    }

    internal static Stream Open(Uri uri)
    {
        using var descriptor = Resolver.OpenFileDescriptor(uri, "r")
            ?? throw new IOException("El archivo ya no está disponible.");
        var handle = new SafeFileHandle((IntPtr)descriptor.DetachFd(), ownsHandle: true);
        try { return new FileStream(handle, FileAccess.Read); }
        catch { handle.Dispose(); throw; }
    }

    internal static async Task<T> ReadSeekableAsync<T>(Stream source, Func<Stream, T> read,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (SupportsRandomAccess(source)) return read(source);

        string path = Path.Combine(FileSystem.CacheDirectory, $"audio-{Guid.NewGuid():N}.tmp");
        await using var temporary = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite,
            FileShare.None, 64 * 1024, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        await source.CopyToAsync(temporary, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return read(temporary);
    }

    private static bool SupportsRandomAccess(Stream stream)
    {
        if (!stream.CanSeek) return false;
        try { _ = stream.Length; return true; }
        catch (NotSupportedException) { return false; }
    }

    internal static void Keep(Uri uri)
    {
        try { Resolver.TakePersistableUriPermission(uri, ActivityFlags.GrantReadUriPermission); }
        catch (Java.Lang.SecurityException) { }
    }

    internal static void KeepOnly(IEnumerable<string?> retained)
    {
        var keep = retained.OfType<string>().Where(s => s.Length > 0).ToHashSet(StringComparer.Ordinal);
        foreach (var permission in Resolver.PersistedUriPermissions ?? [])
        {
            if (permission.Uri is not { } uri || uri.ToString() is not { } id || keep.Contains(id)) continue;
            try { Resolver.ReleasePersistableUriPermission(uri, ActivityFlags.GrantReadUriPermission); }
            catch (Java.Lang.SecurityException) { }
        }
    }
}
