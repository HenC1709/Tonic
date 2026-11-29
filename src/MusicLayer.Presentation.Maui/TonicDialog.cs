using Microsoft.Maui.Controls.Shapes;

namespace MusicLayer.Presentation.Maui;

internal static class TonicDialog
{
    private static readonly Color Ink = Color.FromArgb("#F2F8F7");
    private static readonly Color Secondary = Color.FromArgb("#8BA8A5");
    private static readonly Color Muted = Color.FromArgb("#52706D");
    private static readonly Color Mint = Color.FromArgb("#25E8A4");
    private static readonly Color Coral = Color.FromArgb("#FF9D91");
    private static readonly Color DarkInk = Color.FromArgb("#041410");

    public static Task<string?> Prompt(string title, string message, string accept, string cancel, string initialValue = "") =>
        Show(title, message, accept, cancel, initialValue);

    public static async Task<bool> Alert(string title, string message, string accept, string? cancel = null) =>
        await Show(title, message, accept, cancel) is not null;

    public static async Task<string?> Actions(string title, string cancel, params string[] options)
    {
        int index = await Choose(title, cancel, options);
        return index >= 0 ? options[index] : null;
    }

    public static async Task<int> Choose(string title, string cancel, IReadOnlyList<string> options) =>
        int.TryParse(await Show(title, null, null, cancel, options: options), out int index) ? index : -1;

    private static async Task<string?> Show(string title, string? message, string? accept, string? cancel,
        string? initial = null, IReadOnlyList<string>? options = null)
    {
        var navigation = Shell.Current.Navigation;
        var page = new ContentPage
        {
            BackgroundColor = Color.FromArgb("#050D10"),
            SafeAreaEdges = SafeAreaEdges.All
        };

        var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool closing = false;
        async Task Close(string? value)
        {
            if (closing) return;
            closing = true;
            await navigation.PopModalAsync(false);
            (Shell.Current as AppShell)?.NotifyBackStateChanged();
            result.TrySetResult(value);
        }

        page.Disappearing += (_, _) =>
        {
            (Shell.Current as AppShell)?.NotifyBackStateChanged();
            if (!closing) result.TrySetResult(null);
        };

        var form = new VerticalStackLayout { Spacing = 14 };

        // Header with emerald accent bar, title, optional subtitle, and circular close button
        var header = new Grid
        {
            ColumnDefinitions = [new(new GridLength(4)), new(GridLength.Star), new(GridLength.Auto)],
            ColumnSpacing = 12
        };
        header.Add(new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 2 },
            BackgroundColor = Mint,
            Margin = new Thickness(0, 2)
        }, 0);

        var titleStack = new VerticalStackLayout { Spacing = 2, VerticalOptions = LayoutOptions.Center };
        var heading = new Label
        {
            Text = title,
            FontSize = 19,
            FontAttributes = FontAttributes.Bold,
            TextColor = Ink,
            MaxLines = 2,
            LineBreakMode = LineBreakMode.TailTruncation
        };
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
        titleStack.Children.Add(heading);
        if (initial is not null && message is not null)
        {
            titleStack.Children.Add(new Label
            {
                Text = message,
                FontSize = 12,
                TextColor = Secondary
            });
        }
        header.Add(titleStack, 1);

        var closeBtn = new Button
        {
            Text = "✕",
            FontSize = 14,
            WidthRequest = 44,
            HeightRequest = 44,
            Padding = 0,
            CornerRadius = 22,
            BackgroundColor = Color.FromArgb("#B808181D"),
            BorderColor = Color.FromArgb("#292DE2A8"),
            BorderWidth = 1,
            TextColor = Secondary,
            VerticalOptions = LayoutOptions.Start
        };
        SemanticProperties.SetDescription(closeBtn, "Cerrar");
        closeBtn.Clicked += async (_, _) => await Close(null);
        header.Add(closeBtn, 2);
        form.Add(header);

        // Message body (for alerts / track info)
        if (initial is null && message is not null)
        {
            var infoCard = new Border
            {
                BackgroundColor = Color.FromArgb("#B8061418"),
                Stroke = Color.FromArgb("#242DE2A8"),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 14 },
                Padding = new Thickness(14, 12),
                Content = new Label
                {
                    Text = message,
                    TextColor = Color.FromArgb("#C8DBD8"),
                    FontSize = 13.5,
                    LineHeight = 1.4
                }
            };
            form.Add(infoCard);
        }

        // Styled text input card (Create / Rename Playlist, etc.)
        var input = new Entry
        {
            Text = initial,
            Placeholder = message ?? "Escribe aquí…",
            PlaceholderColor = Muted,
            TextColor = Ink,
            BackgroundColor = Colors.Transparent,
            FontSize = 15,
            MinimumHeightRequest = 46,
            ReturnType = ReturnType.Done
        };
        if (initial is not null)
        {
            var inputCard = new Border
            {
                BackgroundColor = Color.FromArgb("#CC040D10"),
                Stroke = Color.FromArgb("#5925E8A4"),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle { CornerRadius = 14 },
                Padding = new Thickness(14, 2),
                Content = input
            };
            form.Add(inputCard);
            input.Completed += async (_, _) =>
            {
                if (!string.IsNullOrWhiteSpace(input.Text))
                    await Close(input.Text);
            };
        }

        // Styled glass option list (Actions / Choose)
        if (options is not null)
        {
            var optionRows = new VerticalStackLayout { Spacing = 7 };
            for (int i = 0; i < options.Count; i++)
            {
                int idx = i;
                string labelText = options[i];
                bool isAccent = labelText.StartsWith('+') || labelText.StartsWith("Importar carpeta", StringComparison.OrdinalIgnoreCase);
                bool isDestructive = labelText.Contains("Eliminar", StringComparison.OrdinalIgnoreCase) ||
                                     labelText.Contains("Quitar", StringComparison.OrdinalIgnoreCase);

                var rowContent = new Grid
                {
                    ColumnDefinitions = [new(GridLength.Star), new(GridLength.Auto)],
                    ColumnSpacing = 10,
                    Padding = new Thickness(14, 12),
                    InputTransparent = true
                };
                rowContent.Add(new Label
                {
                    Text = labelText,
                    FontSize = 13.5,
                    FontAttributes = isAccent ? FontAttributes.Bold : FontAttributes.None,
                    TextColor = isDestructive ? Coral : isAccent ? Mint : Ink,
                    VerticalOptions = LayoutOptions.Center,
                    MaxLines = 2,
                    LineBreakMode = LineBreakMode.TailTruncation
                }, 0);
                rowContent.Add(new Label
                {
                    Text = "›",
                    FontSize = 18,
                    TextColor = isDestructive ? Coral : isAccent ? Mint : Muted,
                    VerticalOptions = LayoutOptions.Center
                }, 1);

                var tap = new Button
                {
                    BackgroundColor = Colors.Transparent,
                    MinimumHeightRequest = 48,
                    Padding = 0
                };
                SemanticProperties.SetDescription(tap, labelText);
                tap.Clicked += async (_, _) => await Close(idx.ToString());

                var wrapper = new Grid { MinimumHeightRequest = 48 };
                wrapper.Children.Add(rowContent);
                wrapper.Children.Add(tap);

                optionRows.Children.Add(new Border
                {
                    BackgroundColor = isAccent ? Color.FromArgb("#1F25E8A4") : Color.FromArgb("#B808181D"),
                    Stroke = Color.FromArgb(isDestructive ? "#4DF4847C" : isAccent ? "#5925E8A4" : "#292DE2A8"),
                    StrokeThickness = 1,
                    StrokeShape = new RoundRectangle { CornerRadius = 14 },
                    Content = wrapper
                });
            }

            if (options.Count > 6)
            {
                form.Add(new ScrollView
                {
                    MaximumHeightRequest = 340,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Never,
                    Content = optionRows
                });
            }
            else
            {
                form.Add(optionRows);
            }
        }

        // Pill footer buttons
        if (accept is not null || cancel is not null)
        {
            var footer = new Grid
            {
                ColumnDefinitions = accept is not null && cancel is not null
                    ? [new(GridLength.Star), new(GridLength.Star)]
                    : [new(GridLength.Star)],
                ColumnSpacing = 10,
                Margin = new Thickness(0, 4, 0, 0)
            };

            if (cancel is not null)
            {
                var cancelButton = new Button
                {
                    Text = cancel,
                    BackgroundColor = Color.FromArgb("#B808181D"),
                    BorderColor = Color.FromArgb("#292DE2A8"),
                    BorderWidth = 1,
                    TextColor = Secondary,
                    FontSize = 13.5,
                    FontAttributes = FontAttributes.Bold,
                    CornerRadius = 23,
                    MinimumHeightRequest = 46
                };
                cancelButton.Clicked += async (_, _) => await Close(null);
                footer.Add(cancelButton, 0);
            }

            if (accept is not null)
            {
                var acceptButton = new Button
                {
                    Text = accept,
                    BackgroundColor = Mint,
                    TextColor = DarkInk,
                    FontSize = 13.5,
                    FontAttributes = FontAttributes.Bold,
                    CornerRadius = 23,
                    MinimumHeightRequest = 46
                };
                if (initial is not null)
                {
                    void SyncAccept()
                    {
                        bool valid = !string.IsNullOrWhiteSpace(input.Text);
                        acceptButton.IsEnabled = valid;
                        acceptButton.Opacity = valid ? 1.0 : 0.45;
                    }
                    SyncAccept();
                    input.TextChanged += (_, _) => SyncAccept();
                }
                acceptButton.Clicked += async (_, _) => await Close(initial is null ? accept : input.Text);
                footer.Add(acceptButton, cancel is not null ? 1 : 0);
            }

            form.Add(footer);
        }

        var card = new Border
        {
            Content = form,
            BackgroundColor = Color.FromArgb("#E80B1D22"),
            Stroke = Color.FromArgb("#4D25E8A4"),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle { CornerRadius = 22 },
            Padding = new Thickness(18, 18),
            Margin = new Thickness(18, 24),
            MaximumWidthRequest = 460,
            VerticalOptions = LayoutOptions.Center
        };

        var root = new Grid
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0.5, 0),
                EndPoint = new Point(0.5, 1),
                GradientStops =
                [
                    new GradientStop(Color.FromArgb("#061013"), 0f),
                    new GradientStop(Color.FromArgb("#050D10"), 0.5f),
                    new GradientStop(Color.FromArgb("#071418"), 1f)
                ]
            }
        };
        root.Children.Add(new Grid
        {
            InputTransparent = true,
            Background = new RadialGradientBrush
            {
                Center = new Point(0.85, 0.12),
                Radius = 0.72,
                GradientStops =
                [
                    new GradientStop(Color.FromArgb("#301FE5A1"), 0f),
                    new GradientStop(Color.FromArgb("#14145E54"), 0.5f),
                    new GradientStop(Color.FromArgb("#00050D10"), 1f)
                ]
            }
        });
        root.Children.Add(new Grid
        {
            InputTransparent = true,
            Background = new RadialGradientBrush
            {
                Center = new Point(0.18, 0.85),
                Radius = 0.65,
                GradientStops =
                [
                    new GradientStop(Color.FromArgb("#2825E8A4"), 0f),
                    new GradientStop(Color.FromArgb("#140D3B38"), 0.54f),
                    new GradientStop(Color.FromArgb("#00050D10"), 1f)
                ]
            }
        });
        root.Children.Add(new ScrollView
        {
            Content = card,
            VerticalOptions = LayoutOptions.Center,
            VerticalScrollBarVisibility = ScrollBarVisibility.Never
        });

        page.Content = root;
        page.Appearing += (_, _) =>
        {
            card.Opacity = 0;
            card.Scale = 0.94;
            card.TranslationY = 14;
            _ = Task.WhenAll(
                card.FadeToAsync(1, 180, Easing.CubicOut),
                card.ScaleToAsync(1, 180, Easing.CubicOut),
                card.TranslateToAsync(0, 0, 180, Easing.CubicOut));
            if (initial is not null)
                input.Focus();
        };

        await navigation.PushModalAsync(page, false);
        (Shell.Current as AppShell)?.NotifyBackStateChanged();
        return await result.Task;
    }
}
