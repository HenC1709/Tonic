using Microsoft.Maui.Controls.Shapes;

namespace MusicLayer.Presentation.Maui;

internal static class TonicDialog
{
    private static readonly Color Ink = Color.FromArgb("#F2F8F7");
    private static readonly Color Mint = Color.FromArgb("#25E8A4");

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
        var page = new ContentPage { BackgroundColor = Color.FromArgb("#050D10"), SafeAreaEdges = SafeAreaEdges.All };
        var result = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        bool closing = false;
        async Task Close(string? value)
        {
            if (closing) return;
            closing = true;
            await navigation.PopModalAsync(false);
            result.TrySetResult(value);
        }
        page.Disappearing += (_, _) => { if (!closing) result.TrySetResult(null); };
        var form = new VerticalStackLayout { Spacing = 12 };
        var heading = new Label { Text = title, FontSize = 22, FontAttributes = FontAttributes.Bold, TextColor = Ink };
        SemanticProperties.SetHeadingLevel(heading, SemanticHeadingLevel.Level1);
        form.Add(heading);
        if (message is not null) form.Add(new Label { Text = message, TextColor = Color.FromArgb("#9AB9B5") });
        var input = new Entry { Text = initial, TextColor = Ink, BackgroundColor = Color.FromArgb("#102B2C"),
            ReturnType = ReturnType.Done };
        if (initial is not null)
        {
            form.Add(input);
            input.Completed += async (_, _) => { if (!string.IsNullOrWhiteSpace(input.Text)) await Close(input.Text); };
        }
        if (options is not null)
        {
            var choices = new CollectionView { ItemsSource = options, SelectionMode = SelectionMode.Single,
                HeightRequest = Math.Min(320, 48 * options.Count), ItemTemplate = new DataTemplate(() =>
                {
                    var label = new Label { Padding = new Thickness(10, 8), MinimumHeightRequest = 48,
                        TextColor = Ink, VerticalTextAlignment = TextAlignment.Center };
                    label.SetBinding(Label.TextProperty, ".");
                    return label;
                }) };
            choices.SelectionChanged += async (_, e) =>
            {
                if (e.CurrentSelection.FirstOrDefault() is string item)
                    await Close(Array.FindIndex(options.ToArray(), value => ReferenceEquals(value, item)).ToString());
            };
            form.Add(choices);
        }
        if (accept is not null)
        {
            var button = new Button { Text = accept, BackgroundColor = Mint, TextColor = Colors.Black };
            if (initial is not null)
            {
                button.IsEnabled = !string.IsNullOrWhiteSpace(initial);
                input.TextChanged += (_, e) => button.IsEnabled = !string.IsNullOrWhiteSpace(e.NewTextValue);
            }
            button.Clicked += async (_, _) => await Close(initial is null ? accept : input.Text);
            form.Add(button);
        }
        if (cancel is not null)
        {
            var button = new Button { Text = cancel, BackgroundColor = Color.FromArgb("#103832"), TextColor = Ink };
            button.Clicked += async (_, _) => await Close(null);
            form.Add(button);
        }
        var card = new Border { Content = form, BackgroundColor = Color.FromArgb("#0B1D22"), Stroke = Mint,
            StrokeShape = new RoundRectangle { CornerRadius = 16 }, Padding = 18, Margin = 16,
            MaximumWidthRequest = 480, VerticalOptions = LayoutOptions.Center };
        page.Content = new ScrollView { Content = card, VerticalOptions = LayoutOptions.Center };
        await navigation.PushModalAsync(page, false);
        return await result.Task;
    }
}
