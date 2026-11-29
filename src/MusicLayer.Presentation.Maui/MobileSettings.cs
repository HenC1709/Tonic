namespace MusicLayer.Presentation.Maui;

internal static class MobileSettings
{
    public static int Volume
    {
        get => Math.Clamp(Preferences.Default.Get(nameof(Volume), 80), 0, 100);
        set => Preferences.Default.Set(nameof(Volume), Math.Clamp(value, 0, 100));
    }

    public static string ImportFolder
    {
        get => Preferences.Default.Get(nameof(ImportFolder), "");
        set => Preferences.Default.Set(nameof(ImportFolder), value);
    }

    public static bool RealtimeLyrics
    {
        get => Preferences.Default.Get(nameof(RealtimeLyrics), true);
        set => Preferences.Default.Set(nameof(RealtimeLyrics), value);
    }

    public static bool FollowLyrics
    {
        get => Preferences.Default.Get(nameof(FollowLyrics), true);
        set => Preferences.Default.Set(nameof(FollowLyrics), value);
    }

    public static bool DimLyrics
    {
        get => Preferences.Default.Get(nameof(DimLyrics), true);
        set => Preferences.Default.Set(nameof(DimLyrics), value);
    }
}
