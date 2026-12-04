using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using MusicLayer.Application.UseCases.Lyrics;
using MusicLayer.Infrastructure.Lyrics;
using MusicLayer.Presentation.Wpf.ViewModels;
using MusicLayer.Shared.ViewModels;

namespace MusicLayer.Presentation.Wpf.Views;

public partial class NowPlayingView : UserControl
{
    private readonly SongThumbnailLoader thumbnails = new();
    private LyricsViewModel? attachedLyrics;
    private MainViewModel? Model => DataContext as MainViewModel;

    public event RoutedEventHandler? ImportRequested;
    public event RoutedEventHandler? LyricsRequested;
    public event RoutedEventHandler? CloseRequested;

    public NowPlayingView()
    {
        InitializeComponent();
        thumbnails.AttachScrollHost(QueueList);
        thumbnails.AttachScrollHost(OverviewScroll);
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => AttachLyrics(Model?.Lyrics);
    private void OnUnloaded(object sender, RoutedEventArgs e) => AttachLyrics(null);

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsLoaded) AttachLyrics((e.NewValue as MainViewModel)?.Lyrics);
    }

    private void AttachLyrics(LyricsViewModel? lyrics)
    {
        if (ReferenceEquals(attachedLyrics, lyrics)) return;
        if (attachedLyrics is not null) attachedLyrics.PropertyChanged -= OnLyricsChanged;
        attachedLyrics = lyrics;
        if (attachedLyrics is not null) attachedLyrics.PropertyChanged += OnLyricsChanged;
        SyncMiniLyrics();
    }

    private void OnLyricsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LyricsViewModel.Status)
            or nameof(LyricsViewModel.Rows)
            or nameof(LyricsViewModel.ActiveLineIndex)
            or nameof(LyricsViewModel.PlainText)
            or nameof(LyricsViewModel.DocumentKind))
        {
            SyncMiniLyrics();
        }
    }

    private void SyncMiniLyrics()
    {
        if (attachedLyrics is not { } lyrics)
            return;

        var kind = lyrics.DocumentKind;
        string badge = kind switch
        {
            LyricsDocumentKind.Synchronized => "SÍNCRONAS",
            LyricsDocumentKind.Plain => "LECTURA",
            LyricsDocumentKind.Instrumental => "INSTRUMENTAL",
            null => "BUSCANDO",
            _ => "SIN LETRA"
        };
        MiniLyricsBadge.Text = badge;
        TopLyricsBadge.Text = kind == LyricsDocumentKind.Synchronized ? "SÍNCRONAS" : "VIVO";

        if (kind == LyricsDocumentKind.Synchronized && lyrics.Rows.Count > 0)
        {
            var rows = lyrics.Rows;
            int active = lyrics.ActiveLineIndex;

            MiniLyricsStatus.Visibility = Visibility.Collapsed;
            MiniLyricsLines.Visibility = Visibility.Visible;

            if (active >= 0 && active < rows.Count)
            {
                bool hasText = !string.IsNullOrWhiteSpace(rows[active].Text);
                int prevIdx = FindNonEmpty(rows, active - 1, -1);
                int next1Idx = FindNonEmpty(rows, active + 1, +1);
                int next2Idx = next1Idx >= 0 ? FindNonEmpty(rows, next1Idx + 1, +1) : -1;

                MiniLyricPrev.Visibility = prevIdx >= 0 ? Visibility.Visible : Visibility.Collapsed;
                MiniLyricPrev.Text = prevIdx >= 0 ? rows[prevIdx].Text : "";

                MiniLyricActive.Text = hasText ? rows[active].Text : "•  •  •";
                MiniLyricActiveRow.Opacity = hasText ? 1.0 : 0.72;

                MiniLyricNext1.Visibility = next1Idx >= 0 ? Visibility.Visible : Visibility.Collapsed;
                MiniLyricNext1.Text = next1Idx >= 0 ? rows[next1Idx].Text : "";

                MiniLyricNext2.Visibility = next2Idx >= 0 ? Visibility.Visible : Visibility.Collapsed;
                MiniLyricNext2.Text = next2Idx >= 0 ? rows[next2Idx].Text : "";
            }
            else
            {
                int first = FindNonEmpty(rows, 0, +1);
                int second = first >= 0 ? FindNonEmpty(rows, first + 1, +1) : -1;
                int third = second >= 0 ? FindNonEmpty(rows, second + 1, +1) : -1;

                MiniLyricPrev.Visibility = Visibility.Collapsed;
                MiniLyricActive.Text = first >= 0 ? rows[first].Text : "♪";
                MiniLyricActiveRow.Opacity = 0.82;

                MiniLyricNext1.Visibility = second >= 0 ? Visibility.Visible : Visibility.Collapsed;
                MiniLyricNext1.Text = second >= 0 ? rows[second].Text : "";

                MiniLyricNext2.Visibility = third >= 0 ? Visibility.Visible : Visibility.Collapsed;
                MiniLyricNext2.Text = third >= 0 ? rows[third].Text : "";
            }
            return;
        }

        if (kind == LyricsDocumentKind.Plain && !string.IsNullOrWhiteSpace(lyrics.PlainText))
        {
            var lines = lyrics.PlainText.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            MiniLyricsStatus.Visibility = Visibility.Collapsed;
            MiniLyricsLines.Visibility = Visibility.Visible;
            MiniLyricPrev.Visibility = Visibility.Collapsed;
            MiniLyricActive.Text = lines.Length > 0 ? lines[0] : "";
            MiniLyricActiveRow.Opacity = 1.0;
            MiniLyricNext1.Visibility = lines.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
            MiniLyricNext1.Text = lines.Length > 1 ? lines[1] : "";
            MiniLyricNext2.Visibility = lines.Length > 2 ? Visibility.Visible : Visibility.Collapsed;
            MiniLyricNext2.Text = lines.Length > 2 ? lines[2] : "";
            return;
        }

        MiniLyricsLines.Visibility = Visibility.Collapsed;
        MiniLyricsStatus.Visibility = Visibility.Visible;
        MiniLyricsStatus.Text = kind switch
        {
            null => "Buscando letra sincronizada…",
            LyricsDocumentKind.Instrumental => "Esta pista está marcada como instrumental.",
            LyricsDocumentKind.TemporarilyUnavailable => "Sin conexión con LRCLIB · Haz clic para abrir Letras.",
            _ => "Sin letra disponible · Haz clic para abrir Letras o asociar un archivo .lrc."
        };
    }

    private static int FindNonEmpty(IReadOnlyList<LyricRow> rows, int start, int step)
    {
        for (int i = start; i >= 0 && i < rows.Count; i += step)
        {
            if (!string.IsNullOrWhiteSpace(rows[i].Text))
                return i;
        }
        return -1;
    }

    private void ResizeView(object sender, SizeChangedEventArgs e)
    {
        double available = Math.Max(140, e.NewSize.Width - 32);
        double side = Math.Clamp(available, 156, 288);
        CoverFrame.Width = CoverFrame.Height = side;
        CoverClip.Rect = new Rect(0, 0, side, side);
    }

    private void ImportFolder(object sender, RoutedEventArgs e) => ImportRequested?.Invoke(this, e);
    private void OpenLyrics(object sender, RoutedEventArgs e) => LyricsRequested?.Invoke(this, e);
    private void OpenLyricsFromCard(object sender, MouseButtonEventArgs e) => LyricsRequested?.Invoke(this, e);
    private void RequestClose(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, e);

    private async void SeekFromWaveform(object? sender, double fraction)
    {
        if (Model is { CanSeek: true } model)
            await model.SeekAsync(fraction);
    }

    private void ToggleFullQueue(object sender, RoutedEventArgs e)
    {
        bool showFull = FullQueueMode.Visibility != Visibility.Visible;
        FullQueueMode.Visibility = showFull ? Visibility.Visible : Visibility.Collapsed;
        OverviewMode.Visibility = showFull ? Visibility.Collapsed : Visibility.Visible;
        if (showFull && Model?.CurrentQueueIndex is >= 0 and int idx && idx < QueueList.Items.Count)
            QueueList.ScrollIntoView(QueueList.Items[idx]);
    }

    private void OpenMoreOptions(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            menu.PlacementTarget = button;
            menu.IsOpen = true;
        }
    }

    private void PopulateMoreOptionsMenu(object sender, RoutedEventArgs e)
    {
        PlaylistSubmenu.Items.Clear();
        var model = Model;
        var row = model?.CoverRow;
        PlaylistSubmenu.IsEnabled = row is not null && model?.Playlists is { CanEdit: true };
        if (row is null || model?.Playlists is not { } playlists) return;

        foreach (var card in playlists.Cards)
        {
            var item = new MenuItem { Header = card.Name };
            var targetId = card.Id;
            item.Click += async (_, _) => await playlists.AddToPlaylistAsync(targetId, row);
            PlaylistSubmenu.Items.Add(item);
        }
        if (playlists.Cards.Count > 0)
            PlaylistSubmenu.Items.Add(new Separator());

        var createNew = new MenuItem { Header = "+ Nueva playlist…" };
        createNew.Click += (_, _) => PromptAndCreatePlaylist([row.Song.FilePath]);
        PlaylistSubmenu.Items.Add(createNew);
    }

    private void AddCurrentToPlaylist(object sender, RoutedEventArgs e)
    {
        if (Model?.CoverRow is not { } row || Model?.Playlists is not { CanEdit: true } playlists) return;

        var menu = new ContextMenu();
        foreach (var card in playlists.Cards)
        {
            var item = new MenuItem { Header = card.Name };
            var id = card.Id;
            item.Click += async (_, _) => await playlists.AddToPlaylistAsync(id, row);
            menu.Items.Add(item);
        }
        if (playlists.Cards.Count > 0)
            menu.Items.Add(new Separator());

        var createItem = new MenuItem { Header = "+ Nueva playlist…" };
        createItem.Click += (_, _) => PromptAndCreatePlaylist([row.Song.FilePath]);
        menu.Items.Add(createItem);

        menu.PlacementTarget = AddPlaylistBtn;
        menu.IsOpen = true;
    }

    private async void PromptAndCreatePlaylist(IReadOnlyList<string> paths)
    {
        if (Model?.Playlists is not { CanEdit: true } playlists) return;
        var name = TonicModal.PromptText(Window.GetWindow(this), "Nueva playlist", "Escribe un nombre para la playlist:", "Crear");
        if (!string.IsNullOrWhiteSpace(name))
            await playlists.CreateQuickPlaylistAsync(name, paths);
    }

    private async void SaveQueueAsPlaylist(object sender, RoutedEventArgs e)
    {
        if (Model is not { Playlists.CanEdit: true } model || model.QueueRows.Count == 0) return;
        var paths = model.QueueRows.Select(r => r.Song.FilePath).ToArray();
        var name = TonicModal.PromptText(Window.GetWindow(this), "Guardar cola como playlist",
            $"Se guardarán {paths.Length} canciones en orden:", "Guardar");
        if (!string.IsNullOrWhiteSpace(name))
            await model.Playlists.CreateQuickPlaylistAsync(name, paths);
    }

    private void ShowTrackInfo(object sender, RoutedEventArgs e)
    {
        if (Model?.CoverSong is not { } song) return;
        var meta = song.Metadata;
        var fields = new List<(string, string)>
        {
            ("Título", song.DisplayName),
            ("Artista", meta?.Artist ?? "Artista desconocido"),
            ("Álbum", meta?.Album ?? "Álbum desconocido"),
            ("Género", string.IsNullOrWhiteSpace(meta?.Genre) ? "—" : meta.Genre),
            ("Formato", song.FileFormat),
            ("Duración", Model?.CoverRow?.DurationText ?? (meta?.Duration is { } d ? $"{(int)d.TotalMinutes:00}:{d.Seconds:00}" : "—"))
        };
        if (meta?.AudioSampleRate is > 0 and var hz) fields.Add(("Frecuencia", $"{hz / 1000d:0.#} kHz"));
        if (meta?.AudioBitrate is > 0 and var kbps) fields.Add(("Tasa de bits", $"{kbps} kb/s"));
        fields.Add(("Archivo", song.FilePath));

        TonicModal.ShowInfo(Window.GetWindow(this), song.DisplayName, fields, Model?.CoverQualityBadge);
    }

    private async void ImportLrcForCurrent(object sender, RoutedEventArgs e)
    {
        if (Model?.CoverSong is not { } song) return;
        await ImportLrcFileAsync(Window.GetWindow(this), song.FilePath, Model.Lyrics);
    }

    internal static async Task ImportLrcFileAsync(Window? owner, string audioPath, LyricsViewModel lyrics)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Seleccionar archivo de letra sincronizada (.lrc)",
            Filter = "Archivos de letras (*.lrc)|*.lrc|Todos los archivos (*.*)|*.*"
        };
        if (dialog.ShowDialog(owner) != true) return;

        try
        {
            string content = await File.ReadAllTextAsync(dialog.FileName);
            string sidecar = Path.ChangeExtension(audioPath, ".lrc");
            try
            {
                await File.WriteAllTextAsync(sidecar, content);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                string fallback = SidecarLrcReader.GetFallbackLrcPath(audioPath);
                Directory.CreateDirectory(Path.GetDirectoryName(fallback)!);
                await File.WriteAllTextAsync(fallback, content);
            }

            await lyrics.ReloadAsync();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TonicModal.ShowInfo(owner, "No se pudo importar la letra",
                [("Detalle", ex.Message)], "ERROR");
        }
    }

    private void OpenFileLocation(object sender, RoutedEventArgs e)
    {
        var path = Model?.CoverSong?.FilePath;
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            Process.Start("explorer.exe", $"/select,\"{path}\"");
    }

    private void CopyFilePath(object sender, RoutedEventArgs e)
    {
        var path = Model?.CoverSong?.FilePath;
        if (!string.IsNullOrWhiteSpace(path))
            Clipboard.SetText(path);
    }

    private async void PlayUpcomingRow(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SongRow row })
            await PlayRowAsync(row);
    }

    private async Task PlayRowAsync(SongRow? row)
    {
        if (row is null || Model is not { IsReady: true } model) return;
        await model.PlayQueueRowAsync(row);
    }

    private async void ActivateRow(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(QueueList, source) is ListBoxItem { Content: SongRow row })
            await PlayRowAsync(row);
    }

    private async void ActivateRowFromKeyboard(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await PlayRowAsync(QueueList.SelectedItem as SongRow);
    }

    private void LoadRowArt(object sender, RoutedEventArgs e) => RefreshThumbnail((Image)sender);
    private void UnloadRowArt(object sender, RoutedEventArgs e) => thumbnails.Unregister((Image)sender);
    private void ChangeRowArt(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is Image { IsLoaded: true } image) RefreshThumbnail(image);
    }

    private void RefreshThumbnail(Image image) => thumbnails.Refresh(image, Model, (ImageSource)Resources["LibraryArtwork"]);
}
