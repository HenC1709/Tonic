using System.IO;
using MusicLayer.Application.Abstractions;
using MusicLayer.Application.UseCases.Library;
using MusicLayer.Application.UseCases.Lyrics;
using MusicLayer.Application.UseCases.Playback;
using MusicLayer.Domain.Entities;
using MusicLayer.Infrastructure.Lyrics;
using MusicLayer.Presentation.Wpf.ViewModels;
using MusicLayer.Shared.ViewModels;
using Xunit;

namespace MusicLayer.Presentation.Tests;

public sealed class MainViewModelTests
{
    [Fact]
    public async Task FilteredLibraryPlaysTheOriginalQueueEntryAndKeepsSessionViewsConsistent()
    {
        var path = Path.GetTempFileName();
        try
        {
            var first = new Song("first.flac", new("Zeta", "Norte", "Uno"));
            var second = new Song(path, new("Alba", "Sur", "Dos") { Genre = "Jazz" });
            await using var vm = CreateViewModel(new FakePlayer(), new FakeScanner(first, second));
            await vm.LoadFolderAsync("música");
            vm.Library.Section = "Géneros";
            vm.Library.Group = Assert.Single(vm.Library.Groups);
            vm.Library.SearchText = "SUR";
            var row = Assert.Single(vm.Library.Rows);
            vm.SelectedLibraryRow = row;
            await vm.PlaySelectedAsync();
            Assert.Same(second, vm.CurrentSong);
            Assert.Equal(1, vm.CurrentSongIndex);
            vm.Library.SearchText = "";
            row.IsFavorite = true;
            vm.Library.Section = "Favoritas";
            Assert.Same(row, Assert.Single(vm.Library.Rows));
            row.IsFavorite = false;
            Assert.Empty(vm.Library.Rows);
            vm.Library.Section = "Recientes";
            Assert.Same(row, Assert.Single(vm.Library.Rows));
        }
        finally { File.Delete(path); }
    }
    [Fact]
    public async Task StartupRestoresTheLibraryAndAppliesMuteBeforeTheFirstPlay()
    {
        var path = Path.GetTempFileName();
        try
        {
            var player = new FakePlayer();
            var song = new Song(path);
            var scanner = new FakeScanner
            {
                Scan = folder =>
                {
                    Assert.Equal("carpeta guardada", folder);
                    Assert.Equal(0, player.VolumePercent);
                    return Task.FromResult<IReadOnlyList<Song>>([song]);
                }
            };
            var settings = new FakePreferences { Saved = new("carpeta guardada", 0) };
            await using var vm = CreateViewModel(player, scanner, preferences: settings);

            await vm.InitializeAsync();

            Assert.Equal(0, vm.VolumePercent);
            Assert.Same(song, Assert.Single(vm.Songs));
            Assert.Null(vm.CurrentSong);
            Assert.Equal(0, player.PlayCount);
            Assert.Empty(settings.FolderWrites);
            Assert.Empty(settings.VolumeWrites);
            await vm.PlayNextAsync();
            Assert.Equal([0], player.VolumesAtStart);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task MissingSavedFolderAndFailedImportPreserveThePreviousPreference()
    {
        var settings = new FakePreferences { Saved = new("carpeta movida", 40) };
        var scanner = new FakeScanner
        {
            Scan = folder => folder == "carpeta nueva"
                ? Task.FromResult<IReadOnlyList<Song>>([])
                : Task.FromException<IReadOnlyList<Song>>(new DirectoryNotFoundException())
        };
        await using var vm = CreateViewModel(new FakePlayer(), scanner, preferences: settings);

        await vm.InitializeAsync();
        Assert.Equal(NoticeKind.FolderError, vm.Notice);
        Assert.Contains("carpeta guardada", vm.Status);
        Assert.True(vm.IsReady);
        Assert.Equal(40, vm.VolumePercent);

        await vm.LoadFolderAsync("otra carpeta ausente");
        Assert.Empty(settings.FolderWrites);
        Assert.Equal("carpeta movida", settings.Saved.LibraryFolder);

        await vm.LoadFolderAsync("carpeta nueva");
        Assert.True(vm.HasImportedFolder);
        Assert.Empty(vm.Songs);
        Assert.Equal(["carpeta nueva"], settings.FolderWrites);
        Assert.Equal(new PlaybackPreferences("carpeta nueva", 40), settings.Saved);
    }

    [Fact]
    public async Task PreferenceFailuresLeaveImportVolumeAndPlaybackAvailable()
    {
        var path = Path.GetTempFileName();
        try
        {
            var player = new FakePlayer();
            var settings = new FakePreferences { FailAccess = true };
            await using var vm = CreateViewModel(player, new FakeScanner(new Song(path)), preferences: settings);

            await vm.InitializeAsync();
            Assert.Equal(100, vm.VolumePercent);
            Assert.Contains("cargar", vm.PreferencesWarning);

            await vm.LoadFolderAsync("musica");
            Assert.Equal(NoticeKind.Imported, vm.Notice);
            Assert.Contains("carpeta", vm.PreferencesWarning);

            vm.VolumePercent = 35;
            await vm.PlayNextAsync();
            Assert.True(vm.IsPlaying);
            Assert.Equal([35], player.VolumesAtStart);
            Assert.Contains("volumen", vm.PreferencesWarning);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ClosingDrainsPendingVolumeChangesAndSavesTheLastAppliedValue()
    {
        var applying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var saving = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var player = new FakePlayer { ApplyVolume = percent => percent == 20 ? applying.Task : Task.CompletedTask };
        var settings = new FakePreferences { BeforeSavingVolume = _ => saving.Task };
        var vm = CreateViewModel(player, new FakeScanner(), preferences: settings);

        vm.VolumePercent = 20;
        vm.VolumePercent = 40;
        vm.VolumePercent = 65;
        var closing = vm.DisposeAsync().AsTask();
        try { Assert.False(closing.IsCompleted); }
        finally { applying.TrySetResult(); }
        try
        {
            await settings.VolumeWriteStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(closing.IsCompleted);
        }
        finally { saving.TrySetResult(); }
        await closing.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([20, 65], player.VolumeRequests);
        Assert.Equal(65, settings.Saved.VolumePercent);
    }

    [Fact]
    public async Task LoadFolderShowsSongsAndCount()
    {
        var player = new FakePlayer();
        var scanner = new FakeScanner(new Song("a.mp3"), new Song("b.wav"));
        await using var vm = CreateViewModel(player, scanner);

        await vm.LoadFolderAsync("cualquier-carpeta");

        Assert.Equal(2, vm.Songs.Count);
        Assert.Equal("2 canciones encontradas.", vm.Status);
        Assert.Equal(NoticeKind.Imported, vm.Notice);
    }

    [Fact]
    public async Task EmptyImportIsDistinctFromFirstLaunchAndScanInProgress()
    {
        var result = new TaskCompletionSource<IReadOnlyList<Song>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var scanner = new FakeScanner { Scan = _ => result.Task };
        await using var vm = CreateViewModel(new FakePlayer(), scanner);
        Assert.False(vm.HasImportedFolder);

        var scan = vm.LoadFolderAsync("vacía");
        Assert.Equal(NoticeKind.Importing, vm.Notice);
        Assert.False(vm.IsReady);
        result.SetResult([]);
        await scan;

        Assert.True(vm.HasImportedFolder);
        Assert.True(vm.IsReady);
        Assert.Empty(vm.Songs);
        Assert.Equal("La carpeta no contiene audio compatible.", vm.Status);
        Assert.False(vm.CanTogglePlayback);
    }

    [Fact]
    public async Task FailedImportKeepsLibraryAndSelectionUntilAnotherImportSucceeds()
    {
        var song = new Song("primera.wav");
        var scanner = new FakeScanner(song);
        await using var vm = CreateViewModel(new FakePlayer(), scanner);
        await vm.LoadFolderAsync("primera");
        vm.SelectedIndex = 0;

        scanner.Scan = _ => throw new UnauthorizedAccessException("acceso denegado");
        await vm.LoadFolderAsync("protegida");
        Assert.Equal(NoticeKind.FolderError, vm.Notice);
        Assert.Same(song, Assert.Single(vm.Songs));
        Assert.Equal(0, vm.SelectedIndex);

        scanner.Scan = _ => Task.FromResult<IReadOnlyList<Song>>([new Song("nueva.wav")]);
        await vm.LoadFolderAsync("otra");
        Assert.Equal(NoticeKind.Imported, vm.Notice);
        Assert.Equal("1 canción encontrada.", vm.Status);
        Assert.Null(vm.StatusDetail);
        Assert.Equal(-1, vm.SelectedIndex);
    }

    [Fact]
    public async Task NavigationUpdatesSelectionByIndexEvenWithDuplicateSongs()
    {
        var path = Path.GetTempFileName();
        try
        {
            var song = new Song(path);
            var player = new FakePlayer();
            var scanner = new FakeScanner(song, song);
            await using var vm = CreateViewModel(player, scanner);

            await vm.LoadFolderAsync("cualquier-carpeta");
            Assert.Equal(-1, vm.SelectedIndex);
            await vm.PlayNextAsync();
            Assert.Equal(0, vm.SelectedIndex);
            await vm.PlayNextAsync();
            Assert.Equal(1, vm.SelectedIndex);
            await vm.PlayNextAsync();
            Assert.Equal(1, vm.SelectedIndex);
            Assert.Equal("No hay una canción siguiente.", vm.Status);
            await vm.PlayPreviousAsync();
            Assert.Equal(0, vm.SelectedIndex);
            Assert.Equal(3, player.PlayCount);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task SelectionAndFolderChangesDoNotReplaceTheActiveTrack()
    {
        var path = Path.GetTempFileName();
        try
        {
            var song = new Song(path);
            var other = new Song(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".mp3"));
            var player = new FakePlayer();
            await using var vm = CreateOnImmediateContext(player, new FakeScanner(song, song, other));
            await vm.LoadFolderAsync("música");

            Assert.False(vm.CanPrevious);
            Assert.True(vm.CanTogglePlayback);
            await vm.TogglePlaybackAsync();
            await vm.PlayNextAsync();
            vm.SelectedIndex = 2;
            Assert.Equal(1, vm.CurrentSongIndex);
            await vm.PlaySelectedAsync(); // The missing file fails before the active output is touched.
            Assert.Equal(NoticeKind.PlaybackError, vm.Notice);
            Assert.Contains(Path.GetFileName(other.FilePath), vm.Status);
            Assert.Same(song, vm.CurrentSong);
            Assert.Equal(1, vm.CurrentSongIndex);

            await vm.TogglePlaybackAsync();
            Assert.Equal("En pausa", vm.PlaybackLabel);
            await vm.LoadFolderAsync("otra carpeta");
            Assert.Same(song, vm.CurrentSong);
            Assert.Equal(-1, vm.CurrentSongIndex);
            await vm.TogglePlaybackAsync();
            Assert.Equal(2, player.PlayCount);
            Assert.Equal(1, player.ResumeCount);
            player.Complete(new IOException("salida desconectada"));
            Assert.Null(vm.CurrentSong);
            Assert.Equal("Sin reproducción", vm.PlaybackLabel);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task PauseKeepsQueuePositionAndIsOnlyAvailableWhilePlaying()
    {
        var first = Path.GetTempFileName();
        var second = Path.GetTempFileName();
        try
        {
            var player = new FakePlayer();
            await using var vm = CreateViewModel(player, new FakeScanner(new Song(first), new Song(second)));
            await vm.LoadFolderAsync("cualquier-carpeta");
            Assert.False(vm.CanPause);
            await vm.PauseAsync();
            Assert.Equal(0, player.PauseCount);

            await vm.PlayNextAsync();
            Assert.True(vm.CanPause);
            await vm.PauseAsync();
            Assert.False(vm.CanPause);
            Assert.Equal("Reproducción pausada.", vm.Status);
            Assert.Equal(0, vm.SelectedIndex);
            await vm.PauseAsync();
            Assert.Equal(1, player.PauseCount);
            Assert.Equal(1, player.PlayCount);

            await vm.PlayNextAsync();
            Assert.Equal(1, vm.SelectedIndex);
            Assert.True(vm.CanPause);
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }
    }

    [Fact]
    public async Task ResumeRestartsPausedOutputWithoutPlayingTheFileAgain()
    {
        var path = Path.GetTempFileName();
        try
        {
            var player = new FakePlayer();
            await using var vm = CreateViewModel(player, new FakeScanner(new Song(path)));
            await vm.LoadFolderAsync("cualquier-carpeta");
            await vm.ResumeAsync();
            Assert.Equal(0, player.ResumeCount);

            await vm.PlayNextAsync();
            Assert.False(vm.CanResume);
            await vm.PauseAsync();
            Assert.True(vm.CanResume);

            await vm.ResumeAsync();
            Assert.Equal("Reproducción reanudada.", vm.Status);
            Assert.Equal(0, vm.SelectedIndex);
            Assert.False(vm.CanResume);
            Assert.True(vm.CanPause);
            await vm.ResumeAsync();
            Assert.Equal(1, player.ResumeCount);
            Assert.Equal(1, player.PlayCount);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StopClearsAudioControlsAndKeepsNavigationPosition(bool pauseFirst)
    {
        var first = Path.GetTempFileName();
        var second = Path.GetTempFileName();
        try
        {
            var player = new FakePlayer();
            await using var vm = CreateViewModel(player, new FakeScanner(new Song(first), new Song(second)));
            await vm.LoadFolderAsync("cualquier-carpeta");
            Assert.False(vm.CanStop);
            await vm.PlayNextAsync();
            if (pauseFirst) await vm.PauseAsync();

            Assert.True(vm.CanStop);
            await vm.StopAsync();

            Assert.Equal("Reproducción detenida.", vm.Status);
            Assert.Null(vm.CurrentSong);
            Assert.Equal(-1, vm.CurrentSongIndex);
            Assert.Equal(0, vm.SelectedIndex);
            Assert.False(vm.CanStop);
            Assert.False(vm.CanPause);
            Assert.False(vm.CanResume);
            await vm.StopAsync();
            Assert.Equal(1, player.StopCount);
            Assert.Equal(1, player.PlayCount);

            await vm.PlayNextAsync();
            Assert.Equal(1, vm.SelectedIndex);
            await vm.StopAsync();
            await vm.PlayPreviousAsync();
            Assert.Equal(0, vm.SelectedIndex);
            Assert.Equal(3, player.PlayCount);
        }
        finally
        {
            File.Delete(first);
            File.Delete(second);
        }
    }

    [Fact]
    public async Task VolumeCanBeSetBeforeAndDuringPlaybackAndIsKeptByTransportControls()
    {
        var path = Path.GetTempFileName();
        try
        {
            var player = new FakePlayer();
            var track = new Song(path);
            await using var vm = CreateViewModel(player, new FakeScanner(track, track));
            await vm.LoadFolderAsync("cualquier-carpeta");

            Assert.Equal(100, vm.VolumePercent);
            vm.VolumePercent = 25;
            await vm.PlayNextAsync();
            Assert.Equal(new[] { 25 }, player.VolumesAtStart);

            vm.VolumePercent = 0;
            Assert.Equal(0, player.VolumePercent);
            Assert.Equal(1, player.PlayCount);

            await vm.PauseAsync();
            await vm.ResumeAsync();
            Assert.Equal(0, player.VolumePercent);
            await vm.StopAsync();
            await vm.PlayNextAsync();

            Assert.Equal(0, vm.VolumePercent);
            Assert.Equal(new[] { 25, 0 }, player.VolumeRequests);
            Assert.Equal(new[] { 25, 0 }, player.VolumesAtStart);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task PlaybackWaitsForTheLatestVolumeAfterRapidChanges()
    {
        var path = Path.GetTempFileName();
        try
        {
            var firstAdjustment = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var player = new FakePlayer
            {
                ApplyVolume = percent => percent == 20 ? firstAdjustment.Task : Task.CompletedTask
            };
            await using var vm = CreateViewModel(player, new FakeScanner(new Song(path)));
            await vm.LoadFolderAsync("cualquier-carpeta");

            vm.VolumePercent = 20;
            vm.VolumePercent = 40;
            vm.VolumePercent = 65;
            var playback = vm.PlayNextAsync();
            var playCountBeforeAdjustment = player.PlayCount;
            firstAdjustment.SetResult();
            await playback;

            Assert.Equal(0, playCountBeforeAdjustment);
            Assert.Equal(new[] { 20, 65 }, player.VolumeRequests);
            Assert.Equal(new[] { 65 }, player.VolumesAtStart);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task VolumeFailureRestoresLastAppliedValue()
    {
        var player = new FakePlayer
        {
            ApplyVolume = percent => percent == 40
                ? Task.FromException(new IOException("audio device unavailable"))
                : Task.CompletedTask
        };
        await using var vm = CreateViewModel(player, new FakeScanner());

        vm.VolumePercent = 75;
        vm.VolumePercent = 40;

        Assert.Equal(75, vm.VolumePercent);
        Assert.Equal(75, player.VolumePercent);
        Assert.Contains("audio device unavailable", vm.Status);
    }

    [Fact]
    public async Task ProgressAdvancesWithOutputAndFreezesWhilePaused()
    {
        var path = Path.GetTempFileName();
        try
        {
            var duration = TimeSpan.FromMinutes(2);
            var player = new FakePlayer { Progress = new(TimeSpan.Zero, duration) };
            await using var vm = CreateViewModel(player, new FakeScanner(new Song(path)));
            await vm.LoadFolderAsync("cualquier-carpeta");
            await vm.PlayNextAsync();
            Assert.Equal("02:00", vm.DurationText);

            player.Progress = new(TimeSpan.FromSeconds(29), duration);
            await vm.RefreshPlaybackProgressAsync();
            Assert.Equal("00:29", vm.ElapsedTimeText);

            player.Progress = new(TimeSpan.FromSeconds(30), duration);
            await vm.PauseAsync();
            Assert.Equal("00:30", vm.ElapsedTimeText);
            Assert.Equal(0.25, vm.ProgressFraction);

            player.Progress = new(TimeSpan.FromSeconds(60), duration);
            await vm.RefreshPlaybackProgressAsync();
            Assert.Equal("00:30", vm.ElapsedTimeText);

            await vm.ResumeAsync();
            await vm.RefreshPlaybackProgressAsync();
            Assert.Equal("01:00", vm.ElapsedTimeText);
            Assert.Equal(0.5, vm.ProgressFraction);

            await vm.StopAsync();
            Assert.Equal("00:00", vm.ElapsedTimeText);
            Assert.Equal("--:--", vm.DurationText);
            Assert.Equal(0, vm.ProgressFraction);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ChangingTrackDiscardsThePreviousTrackReadingInFlight()
    {
        var path = Path.GetTempFileName();
        try
        {
            var previousDuration = TimeSpan.FromMinutes(2);
            var player = new FakePlayer { Progress = new(TimeSpan.Zero, previousDuration) };
            var track = new Song(path);
            await using var vm = CreateViewModel(player, new FakeScanner(track, track));
            await vm.LoadFolderAsync("cualquier-carpeta");
            await vm.PlayNextAsync();

            var oldReading = new TaskCompletionSource<PlaybackProgress?>(TaskCreationOptions.RunContinuationsAsynchronously);
            player.ReadProgress = _ => oldReading.Task;
            var refresh = vm.RefreshPlaybackProgressAsync();
            try
            {
                player.ReadProgress = null;
                player.Progress = new(TimeSpan.Zero, TimeSpan.FromMinutes(3));
                await vm.PlayNextAsync();
            }
            finally
            {
                oldReading.SetResult(new PlaybackProgress(TimeSpan.FromMinutes(1), previousDuration));
                await refresh;
            }

            Assert.Equal(1, vm.SelectedIndex);
            Assert.Equal("03:00", vm.DurationText);
            Assert.Equal("00:00", vm.ElapsedTimeText);
            Assert.Equal(0, vm.ProgressFraction);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task NaturalCompletionResetsProgressAndIgnoresAnOutstandingReading()
    {
        var path = Path.GetTempFileName();
        try
        {
            var duration = TimeSpan.FromMinutes(1);
            var player = new FakePlayer { Progress = new(TimeSpan.FromSeconds(50), duration) };
            await using var vm = CreateOnImmediateContext(player, new FakeScanner(new Song(path)));
            await vm.LoadFolderAsync("cualquier-carpeta");
            await vm.PlayNextAsync();
            Assert.Equal("00:50", vm.ElapsedTimeText);

            var finalReading = new TaskCompletionSource<PlaybackProgress?>(TaskCreationOptions.RunContinuationsAsynchronously);
            player.ReadProgress = _ => finalReading.Task;
            var refresh = vm.RefreshPlaybackProgressAsync();
            try { player.Complete(); }
            finally
            {
                finalReading.SetResult(new PlaybackProgress(duration, duration));
                await refresh;
            }

            Assert.Equal("Reproducción finalizada.", vm.Status);
            Assert.Null(vm.CurrentSong);
            Assert.Equal(-1, vm.CurrentSongIndex);
            Assert.Equal("00:00", vm.ElapsedTimeText);
            Assert.Equal("--:--", vm.DurationText);
            Assert.Equal(0, vm.ProgressFraction);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task FavoriteWritesKeepToggleOrderAndRestoreOutsideTheCurrentFolder()
    {
        var first = new Song(Path.GetFullPath("favorita.flac"));
        var second = new Song(Path.GetFullPath("otra.flac"));
        var prefs = new FakePreferences();
        var firstWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        prefs.BeforeSavingFavorite = isFavorite => isFavorite ? firstWrite.Task : Task.CompletedTask;
        var scanner = new FakeScanner { Scan = folder => Task.FromResult<IReadOnlyList<Song>>(folder == "primera" ? [first] : [second]) };

        var initial = CreateViewModel(new FakePlayer(), scanner, preferences: prefs);
        await initial.LoadFolderAsync("primera");
        initial.SelectedIndex = 0;
        Assert.Same(initial.SongRows[0], initial.CoverRow);
        initial.CoverRow!.IsFavorite = true;
        initial.CoverRow.IsFavorite = false;
        initial.CoverRow.IsFavorite = true;
        await initial.LoadFolderAsync("segunda");
        var closing = initial.DisposeAsync().AsTask();
        Assert.False(closing.IsCompleted);
        firstWrite.SetResult();
        await closing;
        Assert.Equal(new[] { true, false, true }, prefs.FavoriteWrites);

        await using var reopened = CreateViewModel(new FakePlayer(), scanner, preferences: prefs);
        await reopened.InitializeAsync();
        Assert.False(Assert.Single(reopened.SongRows).IsFavorite);
        await reopened.LoadFolderAsync("primera");
        reopened.Library.Section = "Favoritas";
        var restored = Assert.Single(reopened.Library.Rows);
        Assert.Same(first, restored.Song);
        restored.IsFavorite = false;
        Assert.Empty(reopened.Library.Rows);
        Assert.Empty(prefs.Favorites);
    }

    [Fact]
    public async Task PlaylistOrderControlsTheQueueWithoutReplacingLibraryRows()
    {
        var paths = new[] { Path.GetTempFileName(), Path.GetTempFileName(), Path.GetTempFileName() };
        try
        {
            var songs = paths.Select(path => new Song(path)).ToArray();
            var player = new FakePlayer();
            await using var vm = CreateOnImmediateContext(player, new FakeScanner(songs));
            await vm.LoadFolderAsync(".");
            var library = vm.SongRows;
            await vm.PlayPlaylistAsync([library[2], library[0]], 0);
            Assert.Same(songs[2], vm.CurrentSong);
            Assert.Equal(2, vm.CurrentSongIndex);
            Assert.Equal(0, vm.CurrentQueueIndex);
            Assert.Same(library, vm.SongRows);

            player.Complete(filePath: paths[2]);
            Assert.Same(songs[0], vm.CurrentSong);
            Assert.Equal(1, vm.CurrentQueueIndex);
            Assert.False(vm.CanNext);

            vm.IsShuffleEnabled = true;
            Assert.True(vm.CanNext);
            player.Complete(filePath: paths[0]);
            Assert.Same(songs[2], vm.CurrentSong);
            Assert.Same(library, vm.SongRows);

            vm.IsShuffleEnabled = false;
            await vm.PlayNextAsync();
            Assert.Same(songs[0], vm.CurrentSong);
            Assert.False(vm.CanNext);

            vm.SelectedIndex = 1;
            await vm.PlaySelectedAsync();
            Assert.Same(songs[1], vm.CurrentSong);
            Assert.Same(library, vm.QueueRows);
            Assert.True(vm.CanNext);
        }
        finally { foreach (var path in paths) File.Delete(path); }
    }

    [Fact]
    public async Task RandomNextSkipsCurrentTrackAndRetriesTheSameChoiceOnFailure()
    {
        var paths = new[] { Path.GetTempFileName(), Path.GetTempFileName(), Path.GetTempFileName() };
        try
        {
            var songs = paths.Select(path => new Song(path)).ToArray();
            var player = new FakePlayer();
            await using var vm = CreateOnImmediateContext(player, new FakeScanner(songs));
            await vm.LoadFolderAsync(".");
            vm.SelectedIndex = 2;
            await vm.PlaySelectedAsync();
            Assert.False(vm.CanNext);
            var playCount = player.PlayCount;
            vm.IsShuffleEnabled = true;
            Assert.True(vm.CanNext);
            Assert.Equal(playCount, player.PlayCount);

            string? failed = null;
            player.OnPlay = path =>
            {
                failed = path;
                throw new IOException("Audio output failed.");
            };
            await vm.PlayNextAsync();
            Assert.Contains(failed, paths[..2]);
            Assert.True(vm.CanRetryPlayback);

            player.OnPlay = null;
            await vm.RetryPlaybackAsync();
            Assert.Equal(failed, vm.CurrentSong?.FilePath);
            var previous = vm.CurrentSong;
            await vm.PlayNextAsync();
            Assert.NotSame(previous, vm.CurrentSong);
            Assert.True(vm.IsPlaying);
        }
        finally { foreach (var path in paths) File.Delete(path); }
    }

    [Fact]
    public async Task NaturalCompletionPlaysNextAndStopsAtEndOfQueue()
    {
        var paths = new[] { Path.GetTempFileName(), Path.GetTempFileName() };
        try
        {
            var songs = paths.Select(path => new Song(path)).ToArray();
            var player = new FakePlayer();
            await using var vm = CreateOnImmediateContext(player, new FakeScanner(songs));
            await vm.LoadFolderAsync(".");
            await vm.PlayNextAsync();

            player.Complete(filePath: paths[0]);
            Assert.Same(songs[1], vm.CurrentSong);
            Assert.Equal(1, vm.SelectedIndex);
            Assert.True(vm.IsPlaying);

            player.Complete(filePath: paths[1]);
            Assert.Null(vm.CurrentSong);
            Assert.Equal("Reproducción finalizada.", vm.Status);
            Assert.Equal(2, player.PlayCount);
        }
        finally { foreach (var path in paths) File.Delete(path); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompletionDuringTrackStartRespectsWhichTrackEnded(bool incomingTrackEnded)
    {
        var paths = new[] { Path.GetTempFileName(), Path.GetTempFileName(), Path.GetTempFileName() };
        try
        {
            var songs = paths.Select(path => new Song(path)).ToArray();
            var player = new FakePlayer();
            await using var vm = CreateOnImmediateContext(player, new FakeScanner(songs));
            await vm.LoadFolderAsync(".");
            await vm.PlayNextAsync();
            player.OnPlay = path =>
            {
                if (path == paths[1])
                    player.Complete(filePath: incomingTrackEnded ? paths[1] : paths[0]);
            };

            await vm.PlayNextAsync();
            Assert.Same(songs[incomingTrackEnded ? 2 : 1], vm.CurrentSong);
            Assert.True(vm.IsPlaying);
            Assert.Equal(incomingTrackEnded ? 3 : 2, player.PlayCount);
        }
        finally { foreach (var path in paths) File.Delete(path); }
    }

    [Fact]
    public async Task TurningOffAutoAdvanceLeavesManualNextAvailable()
    {
        var paths = new[] { Path.GetTempFileName(), Path.GetTempFileName() };
        try
        {
            var player = new FakePlayer();
            await using var vm = CreateOnImmediateContext(player, new FakeScanner(paths.Select(p => new Song(p)).ToArray()));
            await vm.LoadFolderAsync(".");
            vm.AutoAdvance = false;
            await vm.PlayNextAsync();
            player.Complete(filePath: paths[0]);
            Assert.Null(vm.CurrentSong);
            Assert.Equal(1, player.PlayCount);
            await vm.PlayNextAsync();
            Assert.Equal(paths[1], vm.CurrentSong?.FilePath);
        }
        finally { foreach (var path in paths) File.Delete(path); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReopeningSelectsBookmarkedTrackAndSeeksOnlyWhenThatTrackPlays(bool playBookmark)
    {
        var paths = new[] { Path.GetTempFileName(), Path.GetTempFileName() };
        try
        {
            var clock = new PlaybackProgress(TimeSpan.FromSeconds(37), TimeSpan.FromMinutes(3));
            var prefs = new FakePreferences();
            var scanner = new FakeScanner(paths.Select(p => new Song(p)).ToArray());
            await using (var first = CreateViewModel(new FakePlayer { Progress = clock }, scanner, preferences: prefs))
            {
                await first.LoadFolderAsync(".");
                first.RememberPosition = true;
                first.FollowLyrics = false;
                first.SelectedIndex = 1;
                await first.PlaySelectedAsync();
            }
            var player = new FakePlayer { Progress = clock with { Elapsed = TimeSpan.Zero } };
            await using var reopened = CreateViewModel(player, scanner, preferences: prefs);
            await reopened.InitializeAsync();
            Assert.False(reopened.IsPlaying);
            Assert.True(reopened.RememberPosition);
            Assert.False(reopened.FollowLyrics);
            Assert.Equal(1, reopened.SelectedIndex);
            if (!playBookmark) reopened.SelectedIndex = 0;
            await reopened.TogglePlaybackAsync();
            if (playBookmark) Assert.Equal(clock.Elapsed, Assert.Single(player.SeekRequests));
            else Assert.Empty(player.SeekRequests);
        }
        finally { foreach (var path in paths) File.Delete(path); }
    }

    [Fact]
    public async Task CompletionUpdatesViewModelAndDisposalUnsubscribes()
    {
        var player = new FakePlayer();
        var vm = CreateOnImmediateContext(player);

        player.Complete();
        Assert.Equal("Reproducción finalizada.", vm.Status);

        player.Complete(new IOException("device failed"));
        Assert.Equal(NoticeKind.PlaybackError, vm.Notice);
        Assert.Equal("device failed", vm.StatusDetail);

        await vm.DisposeAsync();
        var status = vm.Status;
        player.Complete();

        Assert.Equal(status, vm.Status);
        Assert.False(vm.IsReady);
    }

    // El ViewModel captura el SynchronizationContext al crearse; aquí se ejecuta en línea.
    private static MainViewModel CreateOnImmediateContext(FakePlayer player, FakeScanner? scanner = null)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new ImmediateContext());
        try
        {
            return CreateViewModel(player, scanner ?? new FakeScanner());
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }

    private sealed class ImmediateContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) => callback(state);
    }

    [Fact]
    public async Task CoverFollowsSelectionBeforePlayAndStaysWithTheActiveSong()
    {
        var path = Path.GetTempFileName();
        try
        {
            var song = new Song(path, new TrackMetadata("Título", "Artista", "Álbum"));
            var other = new Song("otra.flac");
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAABytg0kAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAAAQSURBVBhXY/jPwPCfARkAAB7zAf+x9MCaAAAAAElFTkSuQmCC");
            var loaded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using var vm = CreateViewModel(new FakePlayer(), new FakeScanner(song, other),
                new FakeCoverReader(file => file == path ? png : null));
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(vm.CoverImage) && vm.CoverImage is not null) loaded.TrySetResult();
            };
            await vm.LoadFolderAsync("musica");
            vm.SelectedIndex = 0;
            await loaded.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Null(vm.CurrentSong);
            Assert.True(vm.CoverImage!.IsFrozen);
            var preview = vm.CoverImage;
            await vm.PlaySelectedAsync();
            vm.SelectedIndex = 1;
            await vm.PauseAsync();
            Assert.Same(song, vm.CoverSong);
            Assert.Equal("Artista · Álbum", vm.CoverDescription);
            Assert.Equal("Título", vm.CurrentSong?.DisplayName);
            Assert.Same(preview, vm.CoverImage);
            await vm.StopAsync();
            Assert.Same(other, vm.CoverSong);
            Assert.Equal(other.FolderName, vm.CoverDescription);
            Assert.Null(vm.CoverImage);
        }
        finally { File.Delete(path); }
    }

    private sealed class FakeCoverReader(Func<string, byte[]?> read) : ICoverArtReader
    {
        public byte[]? ReadEmbeddedCover(string filePath) => read(filePath);
    }

    [Fact]
    public async Task SeekingMovesTheLyricEmphasisAndClearsItDuringAnInstrumentalGap()
    {
        var path = Path.GetTempFileName();
        try
        {
            var tags = new TrackMetadata("Título", "Artista", null);
            var player = new FakePlayer { Progress = new(TimeSpan.Zero, TimeSpan.FromMinutes(1)) };
            var lyrics = new FakeLyrics();
            await using var vm = CreateViewModel(player, new FakeScanner(new Song(path, tags)), lyrics: lyrics);
            vm.Lyrics.IsOpen = true;
            await vm.LoadFolderAsync(".");
            await vm.PlayNextAsync();
            var loaded = WaitForLyrics(vm.Lyrics, () => vm.Lyrics.Status == "Letra sincronizada");
            Assert.Single(lyrics.Requests).Reply.SetResult(new(LyricsLookupStatus.Found, new(1, null, null, null,
                null, false, null, "[00:02]Inicio\n[00:08]Dos\n[00:15]Tres\n[00:23]Cuatro\n[00:30]\n[00:45]Final")));
            await loaded;
            var rows = vm.Lyrics.Rows;
            Assert.All(rows, row => Assert.Equal(LyricEmphasis.Distant, row.Emphasis));

            await vm.Lyrics.SeekToLineAsync(rows[2]);
            Assert.Equal(LyricEmphasis.Active, rows[2].Emphasis);
            Assert.Equal(LyricEmphasis.Nearby, rows[1].Emphasis);
            Assert.Equal(LyricEmphasis.Nearby, rows[3].Emphasis);

            await vm.Lyrics.SeekToLineAsync(rows[0]);
            Assert.Equal(LyricEmphasis.Active, rows[0].Emphasis);
            Assert.Equal(LyricEmphasis.Nearby, rows[1].Emphasis);
            Assert.All(rows.Skip(2), row => Assert.Equal(LyricEmphasis.Distant, row.Emphasis));

            await vm.SeekAsync(0.5);
            Assert.Equal(-1, vm.Lyrics.ActiveLineIndex);
            Assert.All(rows, row => Assert.Equal(LyricEmphasis.Distant, row.Emphasis));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task LyricsFollowThePlayingTrackAndClockOnlyWhileOpen()
    {
        var path = Path.GetTempFileName();
        try
        {
            var song = new Song(path, new TrackMetadata("Primera", "Artista", "Álbum"));
            var player = new FakePlayer { Progress = new(TimeSpan.Zero, TimeSpan.FromMinutes(3)) };
            var lyrics = new FakeLyrics();
            await using var vm = CreateViewModel(player, new FakeScanner(song, new Song(path)), lyrics: lyrics);
            await vm.LoadFolderAsync(".");
            await vm.PlayNextAsync();
            vm.SelectedIndex = 1;
            Assert.Empty(lyrics.Requests);

            var loaded = WaitForLyrics(vm.Lyrics, () => vm.Lyrics.ActiveLineIndex == 0);
            vm.Lyrics.IsOpen = true;
            var first = Assert.Single(lyrics.Requests);
            Assert.Equal(song.Metadata, first.Tags);
            Assert.Equal(player.Progress?.Duration, first.Duration);
            first.Reply.SetResult(new(LyricsLookupStatus.Found, new(1, null, null, null, null, false, null,
                "[00:00]Inicio\n[00:10]Final")));
            await loaded;
            var rows = vm.Lyrics.Rows;
            player.Progress = new(TimeSpan.FromSeconds(11), TimeSpan.FromMinutes(3));
            await vm.PauseAsync();
            Assert.True(rows[1].IsActive);
            Assert.False(rows[0].IsActive);
            player.Progress = new(TimeSpan.FromSeconds(3), TimeSpan.FromMinutes(3));
            await vm.RefreshPlaybackProgressAsync();
            Assert.True(rows[1].IsActive);
            await vm.ResumeAsync();
            await vm.RefreshPlaybackProgressAsync();
            Assert.True(rows[0].IsActive);
            Assert.Same(rows, vm.Lyrics.Rows);
            Assert.Single(lyrics.Requests);

            await vm.PlayNextAsync();
            Assert.Equal("Letra no disponible", vm.Lyrics.Status);
            Assert.Empty(vm.Lyrics.Rows);
            Assert.Single(lyrics.Requests);
            await vm.StopAsync();
            Assert.Equal("Reproduce una canción para ver su letra.", vm.Lyrics.Status);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SeekUpdatesTheLyricsInBothDirectionsAndPreservesPlaybackState(bool pause)
    {
        var path = Path.GetTempFileName();
        try
        {
            var song = new Song(path, new TrackMetadata("Título", "Artista", null));
            var duration = TimeSpan.FromSeconds(60);
            var player = new FakePlayer { Progress = new(TimeSpan.Zero, duration) };
            var lyrics = new FakeLyrics();
            await using var vm = CreateViewModel(player, new FakeScanner(song), lyrics: lyrics);
            Assert.False(vm.CanSeek);
            await vm.SeekAsync(0.5);
            Assert.Empty(player.SeekRequests);

            vm.Lyrics.IsOpen = true;
            await vm.LoadFolderAsync(".");
            await vm.PlayNextAsync();
            if (pause) await vm.PauseAsync();
            var loaded = WaitForLyrics(vm.Lyrics, () => vm.Lyrics.ActiveLineIndex == 0);
            Assert.Single(lyrics.Requests).Reply.SetResult(new(LyricsLookupStatus.Found,
                new(1, null, null, null, null, false, null, "[00:00]Inicio con luz\n[00:30]Mitad de noche")));
            await loaded;
            var rows = vm.Lyrics.Rows;
            Assert.True(vm.CanSeek);
            Assert.Equal("Inicio".Length, rows[0].LitTextLength);

            await vm.SeekAsync(0.25);
            Assert.True(rows[0].IsActive);
            Assert.Equal("Inicio con".Length, rows[0].LitTextLength);

            await vm.SeekAsync(0.5);
            Assert.Equal("00:30", vm.ElapsedTimeText);
            Assert.True(rows[1].IsActive);
            Assert.Equal(0, rows[0].LitTextLength);
            Assert.Equal("Mitad".Length, rows[1].LitTextLength);
            await vm.SeekAsync(0.9);
            Assert.Equal(rows[1].Text.Length, rows[1].LitTextLength);
            await vm.SeekAsync(-1);
            Assert.Equal("00:00", vm.ElapsedTimeText);
            Assert.True(rows[0].IsActive);
            Assert.Equal("Inicio".Length, rows[0].LitTextLength);
            Assert.Equal(0, rows[1].LitTextLength);
            await vm.SeekAsync(double.NaN);
            Assert.Equal(new[] { TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(54), TimeSpan.Zero },
                player.SeekRequests);
            Assert.Equal(!pause, vm.IsPlaying);
            Assert.Equal(pause, vm.CanResume);
            Assert.Same(song, vm.CurrentSong);
            Assert.Same(rows, vm.Lyrics.Rows);
            Assert.Single(lyrics.Requests);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task ClockReadStartedBeforeSeekCannotOverwriteTheNewPosition()
    {
        var path = Path.GetTempFileName();
        try
        {
            var duration = TimeSpan.FromMinutes(2);
            var player = new FakePlayer { Progress = new(TimeSpan.Zero, duration) };
            await using var vm = CreateViewModel(player, new FakeScanner(new Song(path)));
            await vm.LoadFolderAsync(".");
            await vm.PlayNextAsync();
            var oldSample = new TaskCompletionSource<PlaybackProgress?>(TaskCreationOptions.RunContinuationsAsynchronously);
            player.ReadProgress = _ => oldSample.Task;
            var refresh = vm.RefreshPlaybackProgressAsync();
            try { await vm.SeekAsync(0.75); }
            finally { oldSample.SetResult(new(TimeSpan.Zero, duration)); }
            await refresh;
            Assert.Equal(0.75, vm.ProgressFraction);
            Assert.Equal("01:30", vm.ElapsedTimeText);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ActivatingVerseSeeksToItsExactTimestampAndPreservesPlayback(bool paused)
    {
        var path = Path.GetTempFileName();
        try
        {
            var song = new Song(path, new TrackMetadata("Título", "Artista", null));
            var player = new FakePlayer { Progress = new(TimeSpan.Zero, TimeSpan.FromSeconds(67)) };
            var lyrics = new FakeLyrics();
            await using var vm = CreateViewModel(player, new FakeScanner(song), lyrics: lyrics);
            vm.Lyrics.IsOpen = true;
            await vm.LoadFolderAsync(".");
            await vm.PlayNextAsync();
            var loaded = WaitForLyrics(vm.Lyrics, () => vm.Lyrics.ActiveLineIndex == 0);
            Assert.Single(lyrics.Requests).Reply.SetResult(new(LyricsLookupStatus.Found,
                new(1, null, null, null, null, false, null, "[00:00]Estribillo\n[00:04]\n[00:17.375]Estribillo\n[01:10]Fuera de pista")));
            await loaded;
            if (paused) await vm.PauseAsync();

            var rows = vm.Lyrics.Rows;
            await vm.Lyrics.SeekToLineAsync(rows[2]);
            Assert.True(rows[2].IsActive);
            Assert.Equal(TimeSpan.FromMilliseconds(17375), Assert.Single(player.SeekRequests));
            await vm.Lyrics.SeekToLineAsync(rows[0]);
            Assert.True(rows[0].IsActive);
            Assert.Equal(paused, vm.CanResume);
            Assert.Equal(!paused, vm.IsPlaying);

            await vm.Lyrics.SeekToLineAsync(rows[1]);
            await vm.Lyrics.SeekToLineAsync(rows[3]);
            await vm.StopAsync();
            await vm.Lyrics.SeekToLineAsync(rows[2]);
            Assert.Equal(2, player.SeekRequests.Count);
            Assert.Single(lyrics.Requests);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task LateLyricsCannotReplaceTheNewTrackAfterSwitchingOrLeavingTheView()
    {
        var path = Path.GetTempFileName();
        try
        {
            var first = new Song(path, new TrackMetadata("A", "Artista", null));
            var second = new Song(path, new TrackMetadata("B", "Artista", null));
            var lyrics = new FakeLyrics();
            await using var vm = CreateViewModel(new FakePlayer(), new FakeScanner(first, second), lyrics: lyrics);
            vm.Lyrics.IsOpen = true;
            await vm.LoadFolderAsync(".");
            await vm.PlayNextAsync();
            await vm.PlayNextAsync();
            Assert.True(lyrics.Requests[0].Token.IsCancellationRequested);
            vm.Lyrics.IsOpen = false;
            Assert.True(lyrics.Requests[1].Token.IsCancellationRequested);
            vm.Lyrics.IsOpen = true;
            var loaded = WaitForLyrics(vm.Lyrics, () => vm.Lyrics.Status == "Letra sin sincronización");
            lyrics.Requests[2].Reply.SetResult(new(LyricsLookupStatus.Found, new(2, "B", "Artista", null, null, false, "Texto B", null)));
            await loaded;
            lyrics.Requests[0].Reply.SetResult(new(LyricsLookupStatus.Instrumental));
            lyrics.Requests[1].Reply.SetException(new IOException());
            await vm.DisposeAsync();
            Assert.Equal("Texto B", vm.Lyrics.PlainText);
            Assert.Equal("Letra sin sincronización", vm.Lyrics.Status);
            Assert.Equal(-1, vm.Lyrics.ActiveLineIndex);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(LyricsLookupStatus.NotFound, "Letra no disponible")]
    [InlineData(LyricsLookupStatus.Instrumental, "Pista instrumental")]
    [InlineData(LyricsLookupStatus.TemporarilyUnavailable, "Letra temporalmente no disponible")]
    public async Task LyricsStatusIsIndependentOfPlayback(LyricsLookupStatus status, string expected)
    {
        var path = Path.GetTempFileName();
        try
        {
            var lyrics = new FakeLyrics();
            var song = new Song(path, new TrackMetadata("Título", "Artista", null));
            await using var vm = CreateViewModel(new FakePlayer(), new FakeScanner(song), lyrics: lyrics);
            vm.Lyrics.IsOpen = true;
            await vm.LoadFolderAsync(".");
            await vm.PlayNextAsync();
            var loaded = WaitForLyrics(vm.Lyrics, () => vm.Lyrics.Status == expected);
            Assert.Single(lyrics.Requests).Reply.SetResult(new(status));
            await loaded;
            Assert.True(vm.IsPlaying);
            Assert.Same(song, vm.CurrentSong);
            Assert.Empty(vm.Lyrics.Rows);
        }
        finally { File.Delete(path); }
    }

    private static Task WaitForLyrics(LyricsViewModel model, Func<bool> condition)
    {
        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        model.PropertyChanged += OnChanged;
        void OnChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (!condition()) return;
            model.PropertyChanged -= OnChanged;
            signal.TrySetResult();
        }
        return signal.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    private sealed class FakeLyrics : ILyricsProvider
    {
        public List<(TrackMetadata Tags, TimeSpan? Duration, CancellationToken Token, TaskCompletionSource<LyricsLookupResult> Reply)> Requests { get; } = [];

        public Task<LyricsLookupResult> LookupAsync(TrackMetadata metadata, TimeSpan? duration, CancellationToken cancellationToken = default)
        {
            // Complete manually, including after cancellation, to exercise out-of-order replies.
            var reply = new TaskCompletionSource<LyricsLookupResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            Requests.Add((metadata, duration, cancellationToken, reply));
            return reply.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task LoadsMatchingSidecarWithoutTrackTagsOrAnOnlineLookup()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(folder.FullName, "Pista de prueba.flac");
            File.WriteAllBytes(path, []);
            await File.WriteAllTextAsync(Path.ChangeExtension(path, ".lrc"), "[00:01.25]Frase de prueba");
            var player = new FakePlayer { Progress = new(TimeSpan.Zero, TimeSpan.FromSeconds(30)) };
            var remote = new FakeLyrics();
            await using var vm = CreateViewModel(player, new FakeScanner(new Song(path)), lyrics: remote, local: new SidecarLrcReader());
            await vm.LoadFolderAsync(folder.FullName);
            await vm.PlayNextAsync();
            var loaded = WaitForLyrics(vm.Lyrics, () => vm.Lyrics.Status == "Letra sincronizada");
            vm.Lyrics.IsOpen = true;
            await loaded;
            await vm.Lyrics.SeekToLineAsync(Assert.Single(vm.Lyrics.Rows));

            Assert.Equal(TimeSpan.FromMilliseconds(1250), Assert.Single(player.SeekRequests));
            Assert.Empty(remote.Requests);
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public async Task RepeatAllAndRepeatOneModesControlQueueWrapAndSingleTrackLoop()
    {
        var paths = new[] { Path.GetTempFileName(), Path.GetTempFileName() };
        try
        {
            var songs = paths.Select(p => new Song(p)).ToArray();
            var player = new FakePlayer();
            await using var vm = CreateOnImmediateContext(player, new FakeScanner(songs));
            await vm.LoadFolderAsync(".");

            vm.SelectedIndex = 1;
            await vm.PlaySelectedAsync();
            Assert.False(vm.CanNext);

            vm.CycleRepeat();
            Assert.Equal(RepeatMode.All, vm.Repeat);
            Assert.True(vm.CanNext);
            Assert.Same(songs[0], Assert.Single(vm.UpcomingQueueRows).Song);

            player.Complete(filePath: paths[1]);
            Assert.Same(songs[0], vm.CurrentSong);

            vm.CycleRepeat();
            Assert.Equal(RepeatMode.One, vm.Repeat);
            player.Complete(filePath: paths[0]);
            Assert.Same(songs[0], vm.CurrentSong);

            vm.CycleRepeat();
            Assert.Equal(RepeatMode.Off, vm.Repeat);
        }
        finally { foreach (var path in paths) File.Delete(path); }
    }

    [Fact]
    public async Task PreviousRestartsCurrentTrackAfterThreeSecondsAndToggleMuteRestoresVolume()
    {
        var path = Path.GetTempFileName();
        try
        {
            var player = new FakePlayer { Progress = new(TimeSpan.FromSeconds(8), TimeSpan.FromMinutes(2)) };
            await using var vm = CreateViewModel(player, new FakeScanner(new Song(path)));
            await vm.LoadFolderAsync(".");
            await vm.PlayNextAsync();

            Assert.True(vm.CanPrevious);
            await vm.PlayPreviousAsync();
            Assert.Equal(TimeSpan.Zero, Assert.Single(player.SeekRequests));

            vm.VolumePercent = 64;
            Assert.False(vm.IsMuted);
            vm.ToggleMute();
            Assert.True(vm.IsMuted);
            Assert.Equal(0, vm.VolumePercent);
            vm.ToggleMute();
            Assert.False(vm.IsMuted);
            Assert.Equal(64, vm.VolumePercent);
        }
        finally { File.Delete(path); }
    }

    private sealed class NoLocalLyrics : ILocalLyricsReader
    {
        public Task<string?> ReadAsync(string audioPath, CancellationToken cancellationToken) => Task.FromResult<string?>(null);
    }

    private static MainViewModel CreateViewModel(FakePlayer player, FakeScanner scanner, ICoverArtReader? covers = null,
        ILyricsProvider? lyrics = null, ILocalLyricsReader? local = null, IPlaybackPreferencesRepository? preferences = null)
        => new(player, new ScanMusicFolder(scanner), new PlaybackSession(new PlaySong(player)),
            new PausePlayback(player), new ResumePlayback(player), new StopPlayback(player), new SetPlaybackVolume(player),
            covers ?? new FakeCoverReader(_ => null), new LoadTrackLyrics(local ?? new NoLocalLyrics(), lyrics ?? new FakeLyrics()),
            new SeekPlayback(player), preferences ?? new FakePreferences());

    private sealed class FakePreferences : IPlaybackPreferencesRepository
    {
        public HashSet<string> Favorites { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<bool> FavoriteWrites { get; } = [];
        public Func<bool, Task> BeforeSavingFavorite { get; set; } = _ => Task.CompletedTask;

        public Task<IReadOnlyList<string>> ReadFavoritesAsync(CancellationToken cancellationToken = default)
            => Task.FromResult<IReadOnlyList<string>>(Favorites.ToArray());

        public async Task SaveFavoriteAsync(string path, bool isFavorite, CancellationToken cancellationToken = default)
        {
            FavoriteWrites.Add(isFavorite);
            await BeforeSavingFavorite(isFavorite);
            if (isFavorite) Favorites.Add(path);
            else Favorites.Remove(path);
        }

        public PlaybackPreferences Saved { get; set; } = new(null, 100);
        public bool FailAccess { get; init; }
        public Func<int, Task> BeforeSavingVolume { get; init; } = _ => Task.CompletedTask;
        public TaskCompletionSource VolumeWriteStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public List<string> FolderWrites { get; } = [];
        public List<int> VolumeWrites { get; } = [];

        public Task<PlaybackPreferences> ReadAsync(CancellationToken cancellationToken = default)
            => FailAccess ? Task.FromException<PlaybackPreferences>(new IOException()) : Task.FromResult(Saved);

        public Task SaveOptionsAsync(PlayerOptions options, CancellationToken cancellationToken = default)
        {
            Saved = Saved with { Options = options, Bookmark = options.RememberPosition ? Saved.Bookmark : null };
            return Task.CompletedTask;
        }

        public Task SaveBookmarkAsync(PlaybackBookmark? bookmark, CancellationToken cancellationToken = default)
        {
            Saved = Saved with { Bookmark = bookmark };
            return Task.CompletedTask;
        }

        public Task SaveFolderAsync(string folder, CancellationToken cancellationToken = default)
        {
            if (FailAccess) return Task.FromException(new IOException());
            FolderWrites.Add(folder);
            Saved = Saved with { LibraryFolder = folder };
            return Task.CompletedTask;
        }

        public async Task SaveVolumeAsync(int volumePercent, CancellationToken cancellationToken = default)
        {
            if (FailAccess) throw new IOException();
            VolumeWrites.Add(volumePercent);
            VolumeWriteStarted.TrySetResult();
            await BeforeSavingVolume(volumePercent);
            Saved = Saved with { VolumePercent = volumePercent };
        }
    }

    private sealed class FakeScanner(params Song[] songs) : IMusicFileScanner
    {
        public Func<string, Task<IReadOnlyList<Song>>> Scan { get; set; }
            = _ => Task.FromResult<IReadOnlyList<Song>>(songs);

        public Task<IReadOnlyList<Song>> ScanAsync(string folder, CancellationToken cancellationToken = default)
            => Scan(folder);
    }

    private sealed class FakePlayer : IAudioPlayer
    {
        public int PlayCount { get; private set; }
        public int PauseCount { get; private set; }
        public int ResumeCount { get; private set; }
        public int StopCount { get; private set; }
        public int VolumePercent { get; private set; } = IAudioPlayer.DefaultVolumePercent;
        public List<int> VolumeRequests { get; } = [];
        public List<int> VolumesAtStart { get; } = [];
        public Func<int, Task> ApplyVolume { get; init; } = _ => Task.CompletedTask;
        public PlaybackProgress? Progress { get; set; }
        public List<TimeSpan> SeekRequests { get; } = [];
        public Func<CancellationToken, Task<PlaybackProgress?>>? ReadProgress { get; set; }
        public Action<string>? OnPlay { get; set; }
        public event EventHandler<PlaybackEndedEventArgs>? PlaybackEnded;
        public Task PlayAsync(string filePath, CancellationToken cancellationToken = default)
        {
            PlayCount++;
            VolumesAtStart.Add(VolumePercent);
            OnPlay?.Invoke(filePath);
            return Task.CompletedTask;
        }
        public void Complete(Exception? error = null, string? filePath = null)
            => PlaybackEnded?.Invoke(this, new PlaybackEndedEventArgs(error, filePath));
        public Task<bool> PauseAsync(CancellationToken cancellationToken = default)
        {
            PauseCount++;
            return Task.FromResult(true);
        }

        public Task<bool> ResumeAsync(CancellationToken cancellationToken = default)
        {
            ResumeCount++;
            return Task.FromResult(true);
        }

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            StopCount++;
            return Task.CompletedTask;
        }

        public async Task SetVolumeAsync(int percent, CancellationToken cancellationToken = default)
        {
            VolumeRequests.Add(percent);
            await ApplyVolume(percent);
            VolumePercent = percent;
        }

        public Task<PlaybackProgress?> GetProgressAsync(CancellationToken cancellationToken = default)
            => ReadProgress?.Invoke(cancellationToken) ?? Task.FromResult(Progress);

        public Task<PlaybackProgress?> SeekAsync(TimeSpan position, CancellationToken cancellationToken = default)
        {
            SeekRequests.Add(position);
            if (Progress is { } progress)
                Progress = progress with { Elapsed = position };
            return Task.FromResult(Progress);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
