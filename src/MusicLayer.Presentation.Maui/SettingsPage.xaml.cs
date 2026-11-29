using MusicLayer.Presentation.Maui.Platforms.Android;
using Android.Provider;

namespace MusicLayer.Presentation.Maui;

public partial class SettingsPage : ContentPage
{
    private readonly AndroidPlayback playback;
    private readonly MobilePlaylists collections;
    private bool initializing;
    internal event EventHandler? PlaybackRequested;
    internal event EventHandler? SearchRequested;
    internal event EventHandler? ImportRequested;

    public SettingsPage(AndroidPlayback playback, MobilePlaylists collections)
    {
        initializing = true;
        InitializeComponent();
        this.playback = playback;
        this.collections = collections;
        Mini.Connect(playback, collections);
        Remember.IsToggled = playback.RememberSession;
        Volume.Value = MobileSettings.Volume;
        Percentage.Text = $"{MobileSettings.Volume} %";
        Realtime.IsToggled = MobileSettings.RealtimeLyrics;
        Follow.IsToggled = MobileSettings.FollowLyrics;
        Dim.IsToggled = MobileSettings.DimLyrics;
        Follow.IsEnabled = Dim.IsEnabled = Realtime.IsToggled;
        initializing = false;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        collections.Changed += RefreshCatalog;
        RefreshCatalog(this, EventArgs.Empty);
        ShowFolder();
    }

    protected override void OnDisappearing()
    {
        collections.Changed -= RefreshCatalog;
        base.OnDisappearing();
    }

    private void RefreshCatalog(object? sender, EventArgs e)
    {
        var catalog = collections.Catalog;
        int albums = catalog.Select(t => t.Row.Song.Metadata?.Album).Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.CurrentCultureIgnoreCase).Count();
        CatalogSummary.Text = $"{catalog.Count} {(catalog.Count == 1 ? "canción" : "canciones")} · {albums} {(albums == 1 ? "álbum" : "álbumes")}";
    }

    private void ShowFolder()
    {
        var saved = MobileSettings.ImportFolder;
        if (saved.Length == 0) { Folder.Text = "Elegida por Android"; return; }
        using var tree = global::Android.Net.Uri.Parse(saved);
        Folder.Text = DocumentsContract.GetTreeDocumentId(tree) ?? saved;
    }

    private async void ChooseFolder(object? sender, EventArgs e)
    {
        try
        {
            if (Platform.CurrentActivity is not MainActivity activity) return;
            if (await activity.PickFolderAsync() is not { } folder) return;
            using (var tree = global::Android.Net.Uri.Parse(folder))
            {
                if (tree is not null) AudioDocuments.Keep(tree);
            }
            MobileSettings.ImportFolder = folder;
            ShowFolder();
        }
        catch (OperationCanceledException) { }
        catch (Exception error) when (error is IOException or Java.Lang.SecurityException)
        {
            await TonicDialog.Alert("Carpeta de música", "No se pudo abrir la carpeta seleccionada.", "Cerrar");
        }
    }

    private void RememberChanged(object? sender, ToggledEventArgs e)
    {
        if (!initializing) playback.SetRememberSession(e.Value);
    }

    private void SetVolume(object? sender, ValueChangedEventArgs e)
    {
        if (initializing) return;
        int percent = (int)Math.Round(e.NewValue);
        playback.SetVolume(percent);
        Percentage.Text = $"{percent} %";
    }

    private void SetLyrics(object? sender, ToggledEventArgs e)
    {
        if (initializing) return;
        if (sender == Realtime)
        {
            MobileSettings.RealtimeLyrics = e.Value;
            Follow.IsEnabled = Dim.IsEnabled = e.Value;
        }
        else if (sender == Follow) MobileSettings.FollowLyrics = e.Value;
        else if (sender == Dim) MobileSettings.DimLyrics = e.Value;
    }

    private async void FutureTheme(object? sender, EventArgs e) =>
        await TonicDialog.Alert("Tema de apariencia", "Este tema estará disponible en futuras versiones.", "Cerrar");

    internal bool HasOpenBackState => Preview.IsVisible;

    internal bool TryHandleBack()
    {
        if (!Preview.IsVisible) return false;
        SetPreviewVisible(false);
        return true;
    }

    internal void ShowStatesPreview() => SetPreviewVisible(true);

    private void TogglePreview(object? sender, EventArgs e) => SetPreviewVisible(!Preview.IsVisible);

    private void SetPreviewVisible(bool show)
    {
        Preview.IsVisible = show;
        SettingsScroll.IsVisible = !show;
        VisualElement incoming = show ? Preview : SettingsScroll;
        incoming.CancelAnimations();
        incoming.Opacity = 0.82;
        incoming.TranslationY = show ? 12 : -8;
        _ = Task.WhenAll(
            incoming.FadeToAsync(1, 180, Easing.CubicOut),
            incoming.TranslateToAsync(0, 0, 180, Easing.CubicOut));
        (Shell.Current as AppShell)?.NotifyBackStateChanged();
    }

    protected override bool OnBackButtonPressed() => TryHandleBack() || base.OnBackButtonPressed();

    private void OpenPlayback(object? sender, EventArgs e) => PlaybackRequested?.Invoke(this, e);
    private void SearchLibrary(object? sender, EventArgs e) => SearchRequested?.Invoke(this, e);
    private void ImportMusic(object? sender, EventArgs e) => ImportRequested?.Invoke(this, e);
}
