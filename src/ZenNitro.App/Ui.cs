using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace ZenNitro.App;

// Компоненты слепка (раздел 10): SetGroup, SetCard, ToggleRow, ChoiceRow,
// ModeOption, CopyRow — собираются кодом, чтобы все плитки были одинаковые.
public static class Ui
{
    public static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    public static readonly FontFamily Mono = new("Consolas");

    private static readonly HashSet<string> OpenCards = new();

    public static T Dyn<T>(this T fe, DependencyProperty p, string key) where T : FrameworkElement
    {
        fe.SetResourceReference(p, key);
        return fe;
    }

    public static TextBlock Text(string s, double size = 14, string brush = "Text", bool bold = false, bool wrap = true)
    {
        var t = new TextBlock { Text = s, FontSize = size, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap };
        if (bold) t.FontWeight = FontWeights.SemiBold;
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    public static TextBlock Hint(string s) { var t = Text(s, 12, "Gray"); t.Margin = new Thickness(0, 2, 0, 6); return t; }

    public static FrameworkElement Group(string title)
    {
        var t = Text(title, 11, "Gray", wrap: false);
        t.FontWeight = FontWeights.Bold;
        t.Margin = new Thickness(4, 18, 0, 6);
        return t;
    }

    // Плитка: шапка (значок 36 в квадрате с подложкой accent 14 %, заголовок
    // 15 полужирный + подпись 12, стрелка ▾), раскрывается по нажатию.
    public static Border Card(string id, string glyph, string title, string subtitle, Func<UIElement> body, bool openByDefault = false)
    {
        var border = new Border { CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 0, 8) };
        border.SetResourceReference(Border.BackgroundProperty, "Card");
        border.SetResourceReference(Border.BorderBrushProperty, "Divider");
        var root = new StackPanel();
        var head = new Grid { Margin = new Thickness(12), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var iconBox = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(10), Margin = new Thickness(0, 0, 12, 0) };
        iconBox.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
        var icon = new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 20, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        iconBox.Child = icon;
        head.Children.Add(iconBox);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        titles.Children.Add(Text(title, 15, bold: true));
        if (subtitle.Length > 0) titles.Children.Add(Text(subtitle, 12, "Gray"));
        Grid.SetColumn(titles, 1);
        head.Children.Add(titles);
        var arrow = new TextBlock { Text = "", FontFamily = Icons, FontSize = 14, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = new Point(0.5, 0.5) };
        arrow.SetResourceReference(TextBlock.ForegroundProperty, "Gray");
        Grid.SetColumn(arrow, 2);
        head.Children.Add(arrow);
        root.Children.Add(head);

        var content = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(14, 10, 14, 14) };
        content.SetResourceReference(Border.BorderBrushProperty, "Divider");
        root.Children.Add(content);
        border.Child = root;

        void SetOpen(bool open)
        {
            if (open)
            {
                OpenCards.Add(id);
                content.Child = body();
                content.Visibility = Visibility.Visible;
                arrow.RenderTransform = new RotateTransform(180);
                border.SetResourceReference(Border.BorderBrushProperty, "AccentBorder");
            }
            else
            {
                OpenCards.Remove(id);
                content.Child = null;
                content.Visibility = Visibility.Collapsed;
                arrow.RenderTransform = null;
                border.SetResourceReference(Border.BorderBrushProperty, "Divider");
            }
        }
        if (openByDefault && !OpenCards.Contains("!" + id)) OpenCards.Add(id);
        SetOpen(OpenCards.Contains(id));
        head.MouseLeftButtonUp += (_, _) =>
        {
            var open = !OpenCards.Contains(id);
            if (!open) OpenCards.Add("!" + id); else OpenCards.Remove("!" + id);
            SetOpen(open);
        };
        return border;
    }

    // Переключатель на всю ширину: «Название — пояснение» → две строки.
    public static FrameworkElement Toggle(string label, bool value, Action<bool> onChange)
    {
        var g = new Grid { Margin = new Thickness(0, 6, 0, 6), Background = Brushes.Transparent, Cursor = Cursors.Hand };
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var parts = label.Split(" — ", 2);
        var sp = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        sp.Children.Add(Text(parts[0], 14));
        if (parts.Length > 1) sp.Children.Add(Text(parts[1], 12, "Gray"));
        g.Children.Add(sp);
        var cb = new CheckBox { IsChecked = value, VerticalAlignment = VerticalAlignment.Center };
        cb.SetResourceReference(FrameworkElement.StyleProperty, "Switch");
        cb.Click += (_, _) => onChange(cb.IsChecked == true);
        Grid.SetColumn(cb, 1);
        g.Children.Add(cb);
        g.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && IsInside(d, cb)) return;
            cb.IsChecked = cb.IsChecked != true;
            onChange(cb.IsChecked == true);
        };
        return g;
    }

    private static bool IsInside(DependencyObject d, DependencyObject parent)
    {
        while (d != null) { if (d == parent) return true; d = VisualTreeHelper.GetParent(d); }
        return false;
    }

    // Выбор чипами: название 14, ниже чипы всех вариантов (перенос строки).
    public static FrameworkElement Choice(string label, IReadOnlyList<(string key, string text)> options, string current, Action<string> onChange)
    {
        var sp = new StackPanel { Margin = new Thickness(0, 6, 0, 6) };
        if (label.Length > 0) sp.Children.Add(Text(label, 14));
        var wrap = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
        var chips = new List<ToggleButton>();
        foreach (var (key, text) in options)
        {
            var chip = new ToggleButton { Content = text, IsChecked = key == current, Tag = key };
            chip.SetResourceReference(FrameworkElement.StyleProperty, "Chip");
            chip.Click += (_, _) =>
            {
                foreach (var c in chips) c.IsChecked = c == chip;
                onChange(key);
            };
            chips.Add(chip);
            wrap.Children.Add(chip);
        }
        sp.Children.Add(wrap);
        return sp;
    }

    public static RadioButton Mode(string group, string title, string hint, bool isChecked, Action onPick)
    {
        var sp = new StackPanel();
        sp.Children.Add(Text(title, 14, bold: true));
        sp.Children.Add(Text(hint, 12, "Gray"));
        var rb = new RadioButton { GroupName = group, IsChecked = isChecked, Content = sp };
        rb.SetResourceReference(FrameworkElement.StyleProperty, "ModeOption");
        rb.Checked += (_, _) => onPick();
        return rb;
    }

    public static Button Btn(string text, Action onClick, bool ghost = false)
    {
        var b = new Button { Content = text };
        b.SetResourceReference(FrameworkElement.StyleProperty, ghost ? "GhostBtn" : "AccentBtn");
        b.Click += (_, _) => onClick();
        return b;
    }

    public static Button Pill(string text, Action onClick)
    {
        var b = new Button { Content = text };
        b.SetResourceReference(FrameworkElement.StyleProperty, "Pill");
        b.Click += (_, _) => onClick();
        return b;
    }

    public static TextBox Field(string hint, string value = "", bool mono = false)
    {
        var t = new TextBox { Tag = hint, Text = value };
        t.SetResourceReference(FrameworkElement.StyleProperty, "Field");
        if (mono) t.FontFamily = Mono;
        return t;
    }

    public static WrapPanel Row(params UIElement[] items)
    {
        var w = new WrapPanel { Margin = new Thickness(0, 2, 0, 2) };
        foreach (var i in items) w.Children.Add(i);
        return w;
    }

    public static StackPanel Stack(params UIElement[] items)
    {
        var s = new StackPanel();
        foreach (var i in items) s.Children.Add(i);
        return s;
    }

    // Строка с копированием: подпись 72 gray 13, значение моно 14, «глаз» и «копировать».
    public static FrameworkElement CopyRow(string label, string value, bool secret = false)
    {
        var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(72) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var l = Text(label, 13, "Gray"); l.VerticalAlignment = VerticalAlignment.Center;
        g.Children.Add(l);
        var shown = !secret;
        var v = Text(secret ? new string('•', Math.Min(12, value.Length)) : value, 14, wrap: false);
        v.FontFamily = Mono; v.VerticalAlignment = VerticalAlignment.Center; v.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(v, 1); g.Children.Add(v);
        if (secret)
        {
            var eye = IconButton("", () => { shown = !shown; v.Text = shown ? value : new string('•', Math.Min(12, value.Length)); });
            Grid.SetColumn(eye, 2); g.Children.Add(eye);
        }
        var copy = IconButton("", () => { try { Clipboard.SetText(value); } catch { } });
        Grid.SetColumn(copy, 3); g.Children.Add(copy);
        return g;
    }

    public static Button IconButton(string glyph, Action onClick, string tip = "")
    {
        var b = new Button { Content = glyph };
        b.SetResourceReference(FrameworkElement.StyleProperty, "IconBtn");
        if (tip.Length > 0) b.ToolTip = tip;
        b.Click += (_, _) => onClick();
        return b;
    }

    public static Color PingColor(int ms) => ms switch
    {
        > 0 and <= 150 => Theme.Col("Accent"),
        > 150 and < 400 => Theme.C("#E8B23A"),
        >= 400 and < 900 => Theme.C("#E87A3A"),
        _ => Theme.C("#E0483C")
    };
}
