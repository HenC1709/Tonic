using Microsoft.Maui.Controls.Shapes;
using MusicLayer.Presentation.Maui.Platforms.Android;

namespace MusicLayer.Presentation.Maui;

public partial class AppShell : Shell
{
    private static readonly Color Primary = Color.FromArgb("#F2F8F7");
    private static readonly Color Secondary = Color.FromArgb("#8BA8A5");
    private static readonly Color Muted = Color.FromArgb("#52706D");
    private static readonly Color Mint = Color.FromArgb("#25E8A4");

    private sealed record MenuRowVisual(Border Card, Border IconTile, Label Chevron);

    private readonly FlyoutItem main = new() { Route = "principal", Title = "Tonic" };
    private readonly FlyoutItem playbackItem = new() { Route = "reproducir", Title = "Reproducción", FlyoutItemIsVisible = false };
    private readonly Dictionary<Tab, MenuRowVisual> menuRows = [];
    private readonly List<Tab> tabHistory = [];
    private readonly LibraryPage library;
    private readonly PlaybackPage playbackPage;
    private readonly PlaylistsPage playlists;
    private readonly SettingsPage settings;
    private readonly Tab libraryTab;
    private readonly Tab playbackTab;
    private Tab? activeTab;
    private bool navigatingBack;

    public AppShell(LibraryPage library, PlaybackPage playbackPage, LyricsPage lyrics, PlaylistsPage playlists, SettingsPage settings)
    {
        InitializeComponent();
        this.library = library;
        this.playbackPage = playbackPage;
        this.playlists = playlists;
        this.settings = settings;

        var menu = new VerticalStackLayout { Spacing = 6 };
        menu.Children.Add(CreateMenuHeader());

        libraryTab = AddTab(menu, "biblioteca", "Biblioteca", "sixteenth_notes.png",
            "Explora tu música, artistas y álbumes", () => library);
        var lyricsTab = AddTab(menu, "letras", "Letras", "audio_lines.png",
            "Vive tus canciones con letras en vivo", () => lyrics);
        var playlistsTab = AddTab(menu, "playlists", "Playlists", "list_music.png",
            "Crea, organiza y gestiona tus listas", () => playlists);

        menu.Children.Add(CreateMenuRow("Importar música", "Añade archivos a tu biblioteca", "folder_open.png", async () =>
        {
            await SelectTabAsync(libraryTab);
            await library.ImportSongsAsync();
        }).Card);

        var settingsTab = AddTab(menu, "ajustes", "Ajustes", "settings.png",
            "Personaliza Tonic a tu medida", () => settings);

        menu.Children.Add(CreateMenuRow("Archivo y Estados", "Inspecciona estados UI de Tonic", "audio_lines.png", async () =>
        {
            await SelectTabAsync(settingsTab);
            settings.ShowStatesPreview();
        }).Card);

        Shell.SetTabBarIsVisible(playbackPage, false);
        playbackTab = new Tab { Title = "Reproducción", Route = "activa" };
        playbackTab.Items.Add(new ShellContent { Route = "inicio", ContentTemplate = new DataTemplate(() => playbackPage) });
        playbackItem.Items.Add(playbackTab);

        library.PlaybackRequested += async (_, _) => await OpenPlaybackAsync();
        playbackPage.LibraryRequested += async (_, _) => await ReturnFromPlaybackAsync();
        playbackPage.LyricsRequested += async (_, _) => await SelectTabAsync(lyricsTab);
        playbackPage.SearchRequested += async (_, _) =>
        {
            await SelectTabAsync(libraryTab);
            library.OpenSearch();
        };
        playbackPage.ImportRequested += async (_, _) =>
        {
            await SelectTabAsync(libraryTab);
            await library.ImportSongsAsync();
        };
        lyrics.PlaybackRequested += async (_, _) => await OpenPlaybackAsync();
        lyrics.SearchRequested += async (_, _) =>
        {
            await SelectTabAsync(libraryTab);
            library.OpenSearch();
        };
        lyrics.ImportRequested += async (_, _) =>
        {
            await SelectTabAsync(libraryTab);
            await library.ImportSongsAsync();
        };
        playlists.PlaybackRequested += async (_, _) => await OpenPlaybackAsync();
        playlists.SearchRequested += async (_, _) =>
        {
            await SelectTabAsync(libraryTab);
            library.OpenSearch();
        };
        playlists.ImportRequested += async (_, _) =>
        {
            await SelectTabAsync(libraryTab);
            await library.ImportSongsAsync();
        };
        settings.PlaybackRequested += async (_, _) => await OpenPlaybackAsync();
        settings.SearchRequested += async (_, _) =>
        {
            await SelectTabAsync(libraryTab);
            library.OpenSearch();
        };
        settings.ImportRequested += async (_, _) =>
        {
            await SelectTabAsync(libraryTab);
            await library.ImportSongsAsync();
        };

        var root = new Grid
        {
            RowDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
            RowSpacing = 12,
            Padding = new Thickness(16, 18, 16, 16),
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0),
                EndPoint = new Point(0.5, 1),
                GradientStops =
                [
                    new GradientStop(Color.FromArgb("#071519"), 0f),
                    new GradientStop(Color.FromArgb("#050E11"), 0.55f),
                    new GradientStop(Color.FromArgb("#061317"), 1f)
                ]
            }
        };
        root.Add(new ScrollView { Content = menu, VerticalScrollBarVisibility = ScrollBarVisibility.Never }, 0, 0);
        root.Add(CreateMenuFooter(), 0, 1);
        root.SafeAreaEdges = SafeAreaEdges.All;

        FlyoutContent = root;
        Items.Add(main);
        Items.Add(playbackItem);
        activeTab = libraryTab;
        Navigated += OnShellNavigated;
        PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(FlyoutIsPresented))
                NotifyBackStateChanged();
        };
        Loaded += (_, _) => NotifyBackStateChanged();
        UpdateMenuSelection();
        NotifyBackStateChanged();
    }

    private Tab AddTab(VerticalStackLayout menu, string route, string title, string icon, string description,
        Func<ContentPage> createPage)
    {
        var tab = new Tab { Title = title, Icon = icon, Route = route };
        tab.Items.Add(new ShellContent { Route = $"{route}-inicio", ContentTemplate = new DataTemplate(() => createPage()) });
        main.Items.Add(tab);
        var row = CreateMenuRow(title, description, icon, () => SelectTabAsync(tab));
        menuRows.Add(tab, row);
        menu.Children.Add(row.Card);
        return tab;
    }

    private async Task OpenPlaybackAsync()
    {
        FlyoutIsPresented = false;
        if (!ReferenceEquals(CurrentItem, playbackItem))
            await GoToAsync($"//{playbackItem.Route}/{playbackTab.Route}/{playbackTab.Items[0].Route}", animate: false);
    }

    private async Task ReturnFromPlaybackAsync()
    {
        while (tabHistory.Count > 0)
        {
            var previous = tabHistory[^1];
            tabHistory.RemoveAt(tabHistory.Count - 1);
            if (!ReferenceEquals(previous, playbackTab))
            {
                navigatingBack = true;
                await SelectTabAsync(previous);
                return;
            }
        }

        navigatingBack = true;
        await SelectTabAsync(libraryTab);
    }

    private async Task SelectTabAsync(Tab tab)
    {
        FlyoutIsPresented = false;
        if (ReferenceEquals(tab, playbackTab))
        {
            await OpenPlaybackAsync();
            return;
        }

        if (!ReferenceEquals(CurrentItem, main) || !ReferenceEquals(main.CurrentItem, tab))
            await GoToAsync($"//{main.Route}/{tab.Route}/{tab.Items[0].Route}", animate: false);
    }

    private void OnShellNavigated(object? sender, ShellNavigatedEventArgs e)
    {
        var current = (CurrentItem as FlyoutItem)?.CurrentItem as Tab;
        bool tabChanged = current is not null && !ReferenceEquals(current, activeTab);
        if (tabChanged)
        {
            if (!navigatingBack && activeTab is not null)
            {
                if (tabHistory.Count == 0 || !ReferenceEquals(tabHistory[^1], activeTab))
                    tabHistory.Add(activeTab);
                if (tabHistory.Count > 24)
                    tabHistory.RemoveAt(0);
            }
            activeTab = current;
            navigatingBack = false;
            AnimateIncomingPage(fromBottom: ReferenceEquals(current, playbackTab));
        }
        UpdateMenuSelection();
        NotifyBackStateChanged();
    }

    private void AnimateIncomingPage(bool fromBottom = false)
    {
        if (CurrentPage is not ContentPage { Content: { } content }) return;
        content.CancelAnimations();
        content.Opacity = fromBottom ? 0.86 : 0.84;
        content.TranslationY = fromBottom ? 22 : 8;
        uint duration = fromBottom ? 200u : 170u;
        _ = Task.WhenAll(
            content.FadeToAsync(1, duration, Easing.CubicOut),
            content.TranslateToAsync(0, 0, duration, Easing.CubicOut));
    }

    internal void NotifyAppResumed()
    {
        library.TriggerBackgroundSync();
        NotifyBackStateChanged();
    }

    internal bool CanHandleSystemBack =>
        FlyoutIsPresented ||
        Navigation.ModalStack.Count > 0 ||
        ReferenceEquals(CurrentItem, playbackItem) ||
        tabHistory.Count > 0 ||
        HasActivePageInnerBackState();

    internal void NotifyBackStateChanged()
    {
        if (Platform.CurrentActivity is MainActivity activity)
            activity.SyncBackCallback(CanHandleSystemBack);
    }

    private bool HasActivePageInnerBackState() => CurrentPage switch
    {
        LibraryPage => library.HasOpenBackState,
        PlaybackPage => playbackPage.HasOpenBackState,
        PlaylistsPage => playlists.HasOpenBackState,
        SettingsPage => settings.HasOpenBackState,
        _ => false
    };

    private bool TryHandleActivePageBack() => CurrentPage switch
    {
        LibraryPage => library.TryHandleBack(),
        PlaybackPage => playbackPage.TryHandleBack(),
        PlaylistsPage => playlists.TryHandleBack(),
        SettingsPage => settings.TryHandleBack(),
        _ => false
    };

    internal bool HandleSystemBack()
    {
        if (FlyoutIsPresented)
        {
            FlyoutIsPresented = false;
            NotifyBackStateChanged();
            return true;
        }

        if (Navigation.ModalStack.Count > 0)
        {
            _ = Navigation.PopModalAsync(false);
            NotifyBackStateChanged();
            return true;
        }

        if (TryHandleActivePageBack())
        {
            NotifyBackStateChanged();
            return true;
        }

        var currentTab = (CurrentItem as FlyoutItem)?.CurrentItem as Tab;
        while (tabHistory.Count > 0)
        {
            var previous = tabHistory[^1];
            tabHistory.RemoveAt(tabHistory.Count - 1);
            if (!ReferenceEquals(previous, currentTab))
            {
                navigatingBack = true;
                _ = SelectTabAsync(previous);
                NotifyBackStateChanged();
                return true;
            }
        }

        if (ReferenceEquals(CurrentItem, playbackItem))
        {
            navigatingBack = true;
            _ = SelectTabAsync(libraryTab);
            NotifyBackStateChanged();
            return true;
        }

        NotifyBackStateChanged();
        return false;
    }

    protected override bool OnBackButtonPressed() => HandleSystemBack();

    private void UpdateMenuSelection()
    {
        foreach (var (tab, visual) in menuRows)
        {
            bool active = ReferenceEquals(CurrentItem, main) && ReferenceEquals(main.CurrentItem, tab);
            visual.Card.BackgroundColor = active ? Color.FromArgb("#2425E8A4") : Colors.Transparent;
            visual.Card.Stroke = active ? Color.FromArgb("#5925E8A4") : Colors.Transparent;
            visual.IconTile.BackgroundColor = active ? Color.FromArgb("#3325E8A4") : Color.FromArgb("#14FFFFFF");
            visual.Chevron.TextColor = active ? Mint : Muted;
        }
    }

    private Grid CreateMenuHeader()
    {
        var header = new Grid
        {
            ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)],
            ColumnSpacing = 12,
            Margin = new Thickness(0, 0, 0, 14)
        };

        var logoTile = new Border
        {
            WidthRequest = 44,
            HeightRequest = 44,
            StrokeThickness = 1,
            Stroke = Color.FromArgb("#5925E8A4"),
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            BackgroundColor = Color.FromArgb("#103832"),
            Content = new Image { Source = "tonic_desktop.png", Aspect = Aspect.AspectFit, Margin = 4 }
        };
        header.Add(logoTile, 0);

        var brandStack = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
        var title = new Label { FontSize = 18, FontAttributes = FontAttributes.Bold };
        title.FormattedText = new FormattedString
        {
            Spans =
            {
                new Span { Text = "Tonic", TextColor = Primary, FontAttributes = FontAttributes.Bold },
                new Span { Text = ".", TextColor = Mint, FontAttributes = FontAttributes.Bold }
            }
        };
        brandStack.Children.Add(title);
        brandStack.Children.Add(new Label
        {
            Text = "Tu música, con otra dimensión",
            FontSize = 11,
            TextColor = Secondary,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation
        });
        header.Add(brandStack, 1);

        var close = new Button
        {
            Text = "✕",
            FontSize = 15,
            WidthRequest = 44,
            HeightRequest = 44,
            Padding = 0,
            CornerRadius = 22,
            BackgroundColor = Color.FromArgb("#B80B1D22"),
            BorderColor = Color.FromArgb("#292DE2A8"),
            BorderWidth = 1,
            TextColor = Secondary
        };
        SemanticProperties.SetDescription(close, "Cerrar menú");
        close.Clicked += (_, _) => FlyoutIsPresented = false;
        header.Add(close, 2);

        return header;
    }

    private static MenuRowVisual CreateMenuRow(string title, string description, string icon, Func<Task> open)
    {
        var iconTile = new Border
        {
            WidthRequest = 34,
            HeightRequest = 34,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            BackgroundColor = Color.FromArgb("#14FFFFFF"),
            VerticalOptions = LayoutOptions.Center,
            Content = new Image { Source = icon, WidthRequest = 18, HeightRequest = 18 }
        };

        var labels = new VerticalStackLayout { Spacing = 1, VerticalOptions = LayoutOptions.Center };
        labels.Children.Add(new Label
        {
            Text = title,
            TextColor = Primary,
            FontSize = 13.5,
            FontAttributes = FontAttributes.Bold,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation
        });
        labels.Children.Add(new Label
        {
            Text = description,
            TextColor = Secondary,
            FontSize = 11,
            MaxLines = 1,
            LineBreakMode = LineBreakMode.TailTruncation
        });

        var chevron = new Label
        {
            Text = "›",
            FontSize = 18,
            TextColor = Muted,
            VerticalOptions = LayoutOptions.Center
        };

        var content = new Grid
        {
            Padding = new Thickness(10, 8),
            ColumnSpacing = 12,
            InputTransparent = true,
            ColumnDefinitions = [new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto)]
        };
        content.Add(iconTile, 0);
        content.Add(labels, 1);
        content.Add(chevron, 2);

        var action = new Button { BackgroundColor = Colors.Transparent, MinimumHeightRequest = 52, Padding = 0 };
        SemanticProperties.SetDescription(action, $"{title}. {description}");
        action.Clicked += async (_, _) => await open();

        var wrapper = new Grid { MinimumHeightRequest = 54 };
        wrapper.Children.Add(content);
        wrapper.Children.Add(action);

        var card = new Border
        {
            StrokeThickness = 1,
            Stroke = Colors.Transparent,
            StrokeShape = new RoundRectangle { CornerRadius = 15 },
            BackgroundColor = Colors.Transparent,
            Content = wrapper
        };

        return new MenuRowVisual(card, iconTile, chevron);
    }

    private static Border CreateMenuFooter()
    {
        var badgeRow = new HorizontalStackLayout { Spacing = 7 };
        badgeRow.Children.Add(new BoxView
        {
            Color = Mint,
            WidthRequest = 7,
            HeightRequest = 7,
            CornerRadius = 3.5,
            VerticalOptions = LayoutOptions.Center
        });
        badgeRow.Children.Add(new Label
        {
            Text = "MENÚ DE NAVEGACIÓN",
            FontSize = 10,
            FontAttributes = FontAttributes.Bold,
            CharacterSpacing = 0.8,
            TextColor = Primary,
            VerticalOptions = LayoutOptions.Center
        });

        var stack = new VerticalStackLayout { Spacing = 6 };
        stack.Children.Add(badgeRow);
        stack.Children.Add(new Label
        {
            Text = "Accede rápidamente a las principales funciones de Tonic y mantén el control de toda tu experiencia musical.",
            FontSize = 11.5,
            TextColor = Secondary,
            LineHeight = 1.35
        });

        return new Border
        {
            BackgroundColor = Color.FromArgb("#B80B1D22"),
            Stroke = Color.FromArgb("#292DE2A8"),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 16 },
            Padding = new Thickness(14, 12),
            Content = stack
        };
    }
}
