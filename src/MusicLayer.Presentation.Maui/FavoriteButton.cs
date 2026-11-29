using MusicLayer.Presentation.Maui.Platforms.Android;

namespace MusicLayer.Presentation.Maui;

public sealed class FavoriteButton : Button
{
    private AndroidPlayback? playback;
    private MobilePlaylists? collections;

    public FavoriteButton()
    {
        WidthRequest = HeightRequest = 44;
        Padding = 0;
        CornerRadius = 22;
        FontSize = 22;
        TextColor = Color.FromArgb("#25E8A4");
        BackgroundColor = Color.FromArgb("#103832");
        Loaded += (_, _) => Subscribe();
        Unloaded += (_, _) => Unsubscribe();
        Clicked += Toggle;
    }

    internal void Connect(AndroidPlayback player, MobilePlaylists store)
    {
        Unsubscribe();
        playback = player;
        collections = store;
        if (IsLoaded) Subscribe();
    }

    private void Subscribe()
    {
        if (playback is null || collections is null) return;
        Unsubscribe();
        playback.Changed += Refresh;
        collections.Changed += Refresh;
        Refresh(this, EventArgs.Empty);
    }

    private void Unsubscribe()
    {
        if (playback is not null) playback.Changed -= Refresh;
        if (collections is not null) collections.Changed -= Refresh;
    }

    private void Refresh(object? sender, EventArgs e)
    {
        var uri = playback?.Current?.ContentUri;
        bool marked = collections?.IsFavorite(uri) == true;
        IsEnabled = uri is not null && collections?.Error is null;
        Text = marked ? "♥" : "♡";
        TextColor = Color.FromArgb(marked ? "#25E8A4" : "#8BA8A5");
        SemanticProperties.SetDescription(this, marked ? "Quitar de favoritas" : "Añadir a favoritas");
    }

    private async void Toggle(object? sender, EventArgs e)
    {
        if (playback?.Current?.ContentUri is not { } uri || collections is null) return;
        try { collections.ToggleFavorite(uri); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            await TonicDialog.Alert("Favoritas", "No se pudo guardar el cambio.", "Cerrar");
        }
    }
}
