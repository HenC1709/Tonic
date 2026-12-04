using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using MusicLayer.Presentation.Wpf.ViewModels;
using MusicLayer.Shared.ViewModels;

namespace MusicLayer.Presentation.Wpf.Views;

public partial class LibraryView : UserControl
{
    private readonly SongThumbnailLoader thumbnails = new();
    private readonly List<string> history = ["Canciones"];
    private int historyIndex;
    private bool navigating;
    private MainViewModel? attachedModel;
    private MainViewModel? Model => DataContext as MainViewModel;

    public static readonly DependencyProperty CanGoBackProperty =
        DependencyProperty.Register(nameof(CanGoBack), typeof(bool), typeof(LibraryView));
    public static readonly DependencyProperty CanGoForwardProperty =
        DependencyProperty.Register(nameof(CanGoForward), typeof(bool), typeof(LibraryView));
    public bool CanGoBack => (bool)GetValue(CanGoBackProperty);
    public bool CanGoForward => (bool)GetValue(CanGoForwardProperty);
    public event RoutedEventHandler? ImportRequested;

    public LibraryView()
    {
        InitializeComponent();
        thumbnails.AttachScrollHost(SongList);
        CategoryTabs.SelectionChanged += CategoryChanged;
        SongList.SelectionChanged += (_, _) =>
        {
            if (IsVisible && !thumbnails.IsFastScrolling && SongList.SelectedItem is SongRow row)
                SongList.ScrollIntoView(row);
        };
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => AttachModel(Model);

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (IsLoaded) AttachModel(e.NewValue as MainViewModel);
    }

    private void AttachModel(MainViewModel? model)
    {
        if (ReferenceEquals(attachedModel, model)) return;
        if (attachedModel is not null) attachedModel.PropertyChanged -= OnModelPropertyChanged;
        attachedModel = model;
        if (attachedModel is not null)
        {
            attachedModel.PropertyChanged += OnModelPropertyChanged;
            if (attachedModel.Songs.Count > 0)
                CoverArtCache.PrewarmInBackground(attachedModel.Songs, attachedModel);
        }
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Songs) && attachedModel is { Songs.Count: > 0 } model)
            CoverArtCache.PrewarmInBackground(model.Songs, model);
    }

    private void CategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (navigating || CategoryTabs.SelectedItem is not string section || history[historyIndex] == section) return;
        history.RemoveRange(historyIndex + 1, history.Count - historyIndex - 1);
        history.Add(section);
        historyIndex++;
        UpdateHistory();
    }

    private void GoBack(object sender, RoutedEventArgs e) => Navigate(-1);
    private void GoForward(object sender, RoutedEventArgs e) => Navigate(1);
    private void Navigate(int direction)
    {
        int next = historyIndex + direction;
        if (next < 0 || next >= history.Count || Model is not { } model) return;
        navigating = true;
        try { historyIndex = next; model.Library.Section = history[next]; }
        finally { navigating = false; }
        UpdateHistory();
    }

    private void UpdateHistory()
    {
        SetValue(CanGoBackProperty, historyIndex > 0);
        SetValue(CanGoForwardProperty, historyIndex + 1 < history.Count);
    }

    internal void FocusSearch() { SearchBox.Focus(); SearchBox.SelectAll(); }

    internal void FocusSongList()
    {
        SongList.Focus();
        var item = SongList.SelectedItem ?? SongList.Items.Cast<object>().FirstOrDefault();
        if (item is null) return;
        SongList.ScrollIntoView(item);
        SongList.UpdateLayout();
        (SongList.ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem)?.Focus();
    }

    private void ClearSearchText(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = "";
        SearchBox.Focus();
    }

    private void SearchBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !string.IsNullOrEmpty(SearchBox.Text))
        {
            SearchBox.Text = "";
            e.Handled = true;
        }
    }

    private void ResetFilters(object sender, RoutedEventArgs e)
    {
        if (Model is not { } model) return;
        model.Library.SearchText = "";
        model.Library.Group = null;
        if (model.Library.Section != "Canciones")
            model.Library.Section = "Canciones";
    }

    private void ClearGroupSelection(object sender, RoutedEventArgs e)
    {
        if (Model is { } model) model.Library.Group = null;
    }

    private void ImportFolder(object sender, RoutedEventArgs e) => ImportRequested?.Invoke(this, e);

    private void OpenSortMenu(object sender, RoutedEventArgs e)
    {
        var menu = SortButton.ContextMenu;
        menu.PlacementTarget = SortButton;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void ChooseSort(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { Header: string sort } && Model is { } model)
            model.Library.SortOrder = sort;
    }

    private async Task PlayRowAsync(SongRow? row)
    {
        if (row is null || Model is not { IsReady: true } model) return;
        model.SelectedLibraryRow = row;
        await model.PlaySelectedAsync();
    }

    private async void PlayVisible(object sender, RoutedEventArgs e)
    {
        if (Model?.Library.Rows is not { Count: > 0 } rows) return;
        int startIndex = Model.IsShuffleEnabled ? Random.Shared.Next(rows.Count) : 0;
        await PlayRowAsync(rows[startIndex]);
    }

    private async void PlayRowButton(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: SongRow row })
            await PlayRowAsync(row);
    }

    private async void ActivateRow(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.OriginalSource is not DependencyObject source) return;
        if (ItemsControl.ContainerFromElement(SongList, source) is not ListBoxItem { Content: SongRow row } item) return;
        for (var node = source; node is Visual && node != item; node = VisualTreeHelper.GetParent(node))
            if (node is ButtonBase) return;
        await PlayRowAsync(row);
    }

    private async void ActivateRowFromKeyboard(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.OriginalSource is ButtonBase) return;
        e.Handled = true;
        await PlayRowAsync(SongList.SelectedItem as SongRow);
    }

    private void OpenRowOptions(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: SongRow row } btn)
            ShowTrackContextMenu(row, btn);
    }

    private void OpenRowContextMenuOnRightClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;
        if (ItemsControl.ContainerFromElement(SongList, source) is ListBoxItem { Content: SongRow row } item)
        {
            SongList.SelectedItem = row;
            ShowTrackContextMenu(row, item);
            e.Handled = true;
        }
    }

    private void ShowTrackContextMenu(SongRow row, UIElement target)
    {
        var model = Model;
        if (model is null) return;

        var menu = new ContextMenu();

        var playItem = new MenuItem { Header = "Reproducir ahora" };
        playItem.Click += async (_, _) => await PlayRowAsync(row);
        menu.Items.Add(playItem);

        var favItem = new MenuItem
        {
            Header = row.IsFavorite ? "Quitar de favoritas" : "Añadir a favoritas"
        };
        favItem.Click += (_, _) => row.IsFavorite = !row.IsFavorite;
        menu.Items.Add(favItem);

        if (model.Playlists is { CanEdit: true } playlists)
        {
            var playlistMenu = new MenuItem { Header = "Añadir a una playlist" };
            foreach (var card in playlists.Cards)
            {
                var sub = new MenuItem { Header = card.Name };
                var id = card.Id;
                sub.Click += async (_, _) => await playlists.AddToPlaylistAsync(id, row);
                playlistMenu.Items.Add(sub);
            }
            if (playlists.Cards.Count > 0)
                playlistMenu.Items.Add(new Separator());

            var createSub = new MenuItem { Header = "+ Nueva playlist…" };
            createSub.Click += async (_, _) =>
            {
                var name = TonicModal.PromptText(Window.GetWindow(this), "Nueva playlist",
                    "Nombre de la playlist:", "Crear");
                if (!string.IsNullOrWhiteSpace(name))
                    await playlists.CreateQuickPlaylistAsync(name, [row.Song.FilePath]);
            };
            playlistMenu.Items.Add(createSub);
            menu.Items.Add(playlistMenu);
        }

        menu.Items.Add(new Separator());

        var lrcItem = new MenuItem { Header = "Asociar archivo .lrc…" };
        lrcItem.Click += async (_, _) =>
            await NowPlayingView.ImportLrcFileAsync(Window.GetWindow(this), row.Song.FilePath, model.Lyrics);
        menu.Items.Add(lrcItem);

        var infoItem = new MenuItem { Header = "Información de la pista" };
        infoItem.Click += (_, _) => ShowRowInfo(row);
        menu.Items.Add(infoItem);

        var folderItem = new MenuItem { Header = "Abrir ubicación del archivo" };
        folderItem.Click += (_, _) =>
        {
            if (File.Exists(row.Song.FilePath))
                Process.Start("explorer.exe", $"/select,\"{row.Song.FilePath}\"");
        };
        menu.Items.Add(folderItem);

        menu.PlacementTarget = target;
        menu.IsOpen = true;
    }

    private void ShowRowInfo(SongRow row)
    {
        var song = row.Song;
        var meta = song.Metadata;
        var fields = new List<(string, string)>
        {
            ("Título", song.DisplayName),
            ("Artista", meta?.Artist ?? "Artista desconocido"),
            ("Álbum", meta?.Album ?? "Álbum desconocido"),
            ("Género", string.IsNullOrWhiteSpace(meta?.Genre) ? "—" : meta.Genre),
            ("Formato", song.FileFormat),
            ("Duración", row.DurationText)
        };
        if (meta?.AudioSampleRate is > 0 and var hz) fields.Add(("Frecuencia", $"{hz / 1000d:0.#} kHz"));
        if (meta?.AudioBitrate is > 0 and var kbps) fields.Add(("Tasa de bits", $"{kbps} kb/s"));
        fields.Add(("Archivo", song.FilePath));

        string badge = song.FileFormat is "FLAC" or "WAV" ? "LOSSLESS" : song.FileFormat;
        TonicModal.ShowInfo(Window.GetWindow(this), song.DisplayName, fields, badge);
    }

    private void ResizeView(object sender, SizeChangedEventArgs e)
    {
        double width = e.NewSize.Width;
        bool narrow = width < 680;
        bool veryNarrow = width < 520;
        bool shortView = e.NewSize.Height < 420;

        CategoryTabs.Visibility = veryNarrow || shortView ? Visibility.Collapsed : Visibility.Visible;
        CompactCategory.Visibility = veryNarrow || shortView ? Visibility.Visible : Visibility.Collapsed;
        Summary.Visibility = width < 560 || shortView ? Visibility.Collapsed : Visibility.Visible;
        Breadcrumb.Visibility = width < 500 ? Visibility.Collapsed : Visibility.Visible;
        Shortcut.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        CountBadge.Visibility = width < 620 ? Visibility.Collapsed : Visibility.Visible;
        PlayAllLabel.Visibility = width < 480 ? Visibility.Collapsed : Visibility.Visible;
        ImportLabel.Visibility = width < 460 ? Visibility.Collapsed : Visibility.Visible;
        SortLabel.Visibility = width < 560 ? Visibility.Collapsed : Visibility.Visible;
        Layout.Margin = narrow ? new Thickness(10, 8, 10, 6) : new Thickness(16, 12, 16, 10);
        Title.FontSize = shortView ? 19 : 22;

        bool showAlbum = width >= 560;
        AlbumHeader.Visibility = showAlbum ? Visibility.Visible : Visibility.Collapsed;
        Resources["AlbumColumn"] = showAlbum ? new GridLength(1.05, GridUnitType.Star) : new GridLength(0);
    }

    private void LoadRowArt(object sender, RoutedEventArgs e) => RefreshThumbnail((Image)sender);
    private void UnloadRowArt(object sender, RoutedEventArgs e) => thumbnails.Unregister((Image)sender);
    private void ChangeRowArt(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is Image { IsLoaded: true } image) RefreshThumbnail(image);
    }

    private void RefreshThumbnail(Image image) => thumbnails.Refresh(image, Model, (ImageSource)Resources["LibraryArtwork"]);
}
