using MusicLayer.Presentation.Maui.Platforms.Android;

namespace MusicLayer.Presentation.Maui;

public partial class MiniPlayer : ContentView
{
    private AndroidPlayback? playback;
    private LibraryTrack? displayedTrack;
    private LibraryTrack? seekTrack;
    private bool dragging;
    private bool updatingProgress;
    private readonly IDispatcherTimer clock;
    public event EventHandler? OpenRequested;

    public MiniPlayer()
    {
        InitializeComponent();
        clock = Dispatcher.CreateTimer();
        clock.Interval = TimeSpan.FromMilliseconds(500);
        clock.Tick += (_, _) => UpdateProgress();
        Loaded += (_, _) => Subscribe();
        Unloaded += (_, _) =>
        {
            clock.Stop();
            if (playback is not null) playback.Changed -= Refresh;
        };
    }

    public bool ShowTrackControls
    {
        get => PreviousButton.IsVisible;
        set
        {
            PreviousButton.IsVisible = NextButton.IsVisible = SeekBar.IsVisible = value;
            Progress.IsVisible = !value;
            Grid.SetRow(CoverFrame, value ? 0 : 1);
            Grid.SetRow(TrackDetails, value ? 0 : 1);
            Grid.SetRow(OpenButton, value ? 0 : 1);
            Grid.SetRow(Controls, value ? 2 : 1);
            Grid.SetColumn(Controls, value ? 0 : 2);
            Grid.SetColumnSpan(Controls, value ? 3 : 1);
            Controls.HorizontalOptions = value ? LayoutOptions.Center : LayoutOptions.End;
            Controls.Spacing = value ? 16 : 4;
        }
    }

    private void Previous(object? sender, EventArgs e) => playback?.Previous();
    private void Next(object? sender, EventArgs e) => playback?.Next();

    internal void Connect(AndroidPlayback player)
    {
        playback = player;
        if (IsLoaded) Subscribe();
    }

    private void Subscribe()
    {
        if (playback is null) return;
        playback.Changed -= Refresh;
        playback.Changed += Refresh;
        Refresh(this, EventArgs.Empty);
    }

    private void Refresh(object? sender, EventArgs e)
    {
        var track = playback?.Current;
        IsVisible = track is not null;
        if (!ReferenceEquals(track, displayedTrack))
        {
            displayedTrack = track;
            Cover.Source = track?.ArtworkPath ?? "sixteenth_notes.png";
            TrackTitle.Text = track?.Title;
            Credits.Text = track?.Credits;
        }
        bool playing = playback?.CanPause == true;
        ToggleButton.Source = playing ? "transport_pause.png" : "transport_play.png";
        SemanticProperties.SetDescription(ToggleButton, playing ? "Pausar" : "Reproducir");
        UpdateProgress();
        if (playback?.IsPlaying == true)
        {
            if (!clock.IsRunning) clock.Start();
        }
        else clock.Stop();
    }

    private void UpdateProgress()
    {
        int duration = playback?.Duration ?? 0;
        double progress = duration > 0 ? Math.Clamp((double)playback!.Position / duration, 0, 1) : 0;
        if (!ShowTrackControls)
        {
            Progress.Progress = progress;
            return;
        }
        if (dragging) return;
        updatingProgress = true;
        SeekBar.IsEnabled = duration > 0;
        SeekBar.Value = progress;
        updatingProgress = false;
    }

    private void StartSeek(object? sender, EventArgs e)
    {
        dragging = true;
        seekTrack = playback?.Current;
    }

    private void CompleteSeek(object? sender, EventArgs e)
    {
        dragging = false;
        if (seekTrack is not null && ReferenceEquals(seekTrack, playback?.Current))
            Seek(SeekBar.Value);
        else
            UpdateProgress();
        seekTrack = null;
    }

    private void SeekValueChanged(object? sender, ValueChangedEventArgs e)
    {
        if (!updatingProgress && !dragging && SeekBar.IsEnabled) Seek(e.NewValue);
    }

    private void Seek(double fraction)
    {
        if (playback is { Duration: > 0 } player) player.Seek((int)(fraction * player.Duration), precise: true);
    }

    private void Open(object? sender, EventArgs e) => OpenRequested?.Invoke(this, e);
    private void Toggle(object? sender, EventArgs e) => playback?.Toggle();
}
