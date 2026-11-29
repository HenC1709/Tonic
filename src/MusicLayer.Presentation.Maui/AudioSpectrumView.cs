namespace MusicLayer.Presentation.Maui;

public sealed class AudioSpectrumView : View
{
    public static readonly BindableProperty IsPlayingProperty = BindableProperty.Create(
        nameof(IsPlaying), typeof(bool), typeof(AudioSpectrumView), false);

    public bool IsPlaying
    {
        get => (bool)GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }
}
