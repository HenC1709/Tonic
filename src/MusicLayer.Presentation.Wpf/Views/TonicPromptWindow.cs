using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MusicLayer.Presentation.Wpf.Views;

/// <summary>
/// Dark-emerald glassmorphic modal helper for Tonic WPF (port of MAUI's TonicDialog).
/// </summary>
internal static class TonicModal
{
    public static void ShowInfo(Window? owner, string title, IReadOnlyList<(string Label, string Value)> fields, string? badge = null)
    {
        var window = CreateBaseWindow(owner, title, 420);
        var root = CreateCardShell(title, badge ?? "PISTA");

        var list = new StackPanel { Margin = new Thickness(0, 8, 0, 14) };
        foreach (var (label, value) in fields)
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(118) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var lbl = new TextBlock
            {
                Text = label,
                Foreground = new SolidColorBrush(Color.FromRgb(0x8B, 0xA8, 0xA5)),
                FontSize = 12.5,
                VerticalAlignment = VerticalAlignment.Top
            };
            var val = new TextBlock
            {
                Text = value,
                Foreground = new SolidColorBrush(Color.FromRgb(0xF2, 0xF8, 0xF7)),
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            };
            Grid.SetColumn(val, 1);
            row.Children.Add(lbl);
            row.Children.Add(val);
            list.Children.Add(row);
        }
        root.Body.Children.Add(list);

        var closeBtn = CreatePrimaryButton("Cerrar");
        closeBtn.HorizontalAlignment = HorizontalAlignment.Right;
        closeBtn.IsDefault = true;
        closeBtn.IsCancel = true;
        closeBtn.Click += (_, _) => window.Close();
        root.Body.Children.Add(closeBtn);

        window.Content = root.Outer;
        window.ShowDialog();
    }

    public static string? PromptText(Window? owner, string title, string placeholder, string acceptText = "Guardar")
    {
        var window = CreateBaseWindow(owner, title, 400);
        var root = CreateCardShell(title, "PLAYLIST");

        var boxBorder = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x07, 0x14, 0x19)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x2E, 0x5C, 0x5A)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 6, 10, 6),
            Margin = new Thickness(0, 10, 0, 14)
        };
        var input = new TextBox
        {
            Background = Brushes.Transparent,
            Foreground = new SolidColorBrush(Color.FromRgb(0xF2, 0xF8, 0xF7)),
            CaretBrush = new SolidColorBrush(Color.FromRgb(0x25, 0xE8, 0xA4)),
            BorderThickness = new Thickness(0),
            FontSize = 14,
            MaxLength = 80
        };
        boxBorder.Child = input;

        var hint = new TextBlock
        {
            Text = placeholder,
            Foreground = new SolidColorBrush(Color.FromRgb(0x8B, 0xA8, 0xA5)),
            FontSize = 12.5,
            Margin = new Thickness(0, 4, 0, 0)
        };
        root.Body.Children.Add(hint);
        root.Body.Children.Add(boxBorder);

        string? result = null;
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var cancelBtn = CreateSecondaryButton("Cancelar");
        cancelBtn.IsCancel = true;
        cancelBtn.Margin = new Thickness(0, 0, 8, 0);
        cancelBtn.Click += (_, _) => { window.DialogResult = false; window.Close(); };

        var okBtn = CreatePrimaryButton(acceptText);
        okBtn.IsDefault = true;
        okBtn.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(input.Text)) return;
            result = input.Text.Trim();
            window.DialogResult = true;
            window.Close();
        };

        actions.Children.Add(cancelBtn);
        actions.Children.Add(okBtn);
        root.Body.Children.Add(actions);

        window.Loaded += (_, _) => { input.Focus(); Keyboard.Focus(input); };
        window.Content = root.Outer;
        return window.ShowDialog() == true ? result : null;
    }

    private static Window CreateBaseWindow(Window? owner, string title, double width) => new()
    {
        Title = title,
        Owner = owner,
        Width = width,
        SizeToContent = SizeToContent.Height,
        WindowStartupLocation = owner is not null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
        WindowStyle = WindowStyle.None,
        AllowsTransparency = true,
        Background = Brushes.Transparent,
        ResizeMode = ResizeMode.NoResize,
        ShowInTaskbar = false,
        FontFamily = new FontFamily("Segoe UI")
    };

    private static (Border Outer, StackPanel Body) CreateCardShell(string title, string badge)
    {
        var bg = new LinearGradientBrush(
            Color.FromRgb(0x0D, 0x22, 0x29),
            Color.FromRgb(0x07, 0x13, 0x18),
            new Point(0, 0),
            new Point(1, 1));
        var outer = new Border
        {
            Background = bg,
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x88, 0x25, 0xE8, 0xA4)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(20, 16, 20, 16),
            Margin = new Thickness(8)
        };
        outer.MouseLeftButtonDown += (s, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed && Window.GetWindow(outer) is { } w)
                w.DragMove();
        };

        var body = new StackPanel();
        var badgeBorder = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Background = new SolidColorBrush(Color.FromRgb(0x0D, 0x3B, 0x38)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x66, 0x25, 0xE8, 0xA4)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(0, 0, 0, 6),
            Child = new TextBlock
            {
                Text = badge,
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x25, 0xE8, 0xA4))
            }
        };
        var heading = new TextBlock
        {
            Text = title,
            FontSize = 19,
            FontWeight = FontWeights.Bold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xF2, 0xF8, 0xF7)),
            TextWrapping = TextWrapping.Wrap
        };
        body.Children.Add(badgeBorder);
        body.Children.Add(heading);
        outer.Child = body;
        return (outer, body);
    }

    private static Button CreatePrimaryButton(string text) => new()
    {
        Content = text,
        Cursor = Cursors.Hand,
        Padding = new Thickness(16, 7, 16, 7),
        FontWeight = FontWeights.Bold,
        Foreground = new SolidColorBrush(Color.FromRgb(0x04, 0x18, 0x13)),
        Background = new SolidColorBrush(Color.FromRgb(0x25, 0xE8, 0xA4)),
        BorderThickness = new Thickness(0),
        Template = CreateButtonTemplate(
            Color.FromRgb(0x25, 0xE8, 0xA4),
            Color.FromRgb(0x6B, 0xF5, 0xC4),
            Colors.Transparent)
    };

    private static Button CreateSecondaryButton(string text) => new()
    {
        Content = text,
        Cursor = Cursors.Hand,
        Padding = new Thickness(14, 7, 14, 7),
        Foreground = new SolidColorBrush(Color.FromRgb(0xE2, 0xF0, 0xEE)),
        Background = new SolidColorBrush(Color.FromRgb(0x12, 0x2B, 0x32)),
        BorderThickness = new Thickness(1),
        Template = CreateButtonTemplate(
            Color.FromRgb(0x12, 0x2B, 0x32),
            Color.FromRgb(0x1B, 0x41, 0x48),
            Color.FromRgb(0x33, 0x5B, 0x62))
    };

    private static ControlTemplate CreateButtonTemplate(Color normal, Color hover, Color border)
    {
        var template = new ControlTemplate(typeof(Button));
        var frame = new FrameworkElementFactory(typeof(Border), "Surface");
        frame.SetValue(Border.BackgroundProperty, new SolidColorBrush(normal));
        frame.SetValue(Border.BorderBrushProperty, new SolidColorBrush(border));
        frame.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(10));
        frame.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));

        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        frame.AppendChild(presenter);
        template.VisualTree = frame;

        var hoverTrigger = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hoverTrigger.Setters.Add(new Setter(Border.BackgroundProperty, new SolidColorBrush(hover), "Surface"));
        template.Triggers.Add(hoverTrigger);
        return template;
    }
}
