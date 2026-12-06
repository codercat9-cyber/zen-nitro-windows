using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ZenNitro.Core;
using ZenNitro.Core.Model;
using ZenNitro.Core.Net;

namespace ZenNitro.App;

public partial class MainWindow
{
    private bool _serversOpen;
    private bool _showDead = true;
    private readonly HashSet<string> _openShelves = new();
    private string _serversStatus = "";

    private void OpenSheet(UIElement content, double heightShare = 0)
    {
        SheetContent.Content = content;
        Sheet.Height = heightShare > 0 ? ActualHeight * heightShare : double.NaN;
        Sheet.MaxHeight = ActualHeight * 0.92;
        Overlay.Visibility = Visibility.Visible;
    }

    public void CloseSheet()
    {
        Overlay.Visibility = Visibility.Collapsed;
        SheetContent.Content = null;
        _serversOpen = false;
    }

    private void OnOverlayDim(object sender, MouseButtonEventArgs e) => CloseSheet();

    // ------------------------------------------------------------ серверы
    private StackPanel? _serversList;
    private TextBlock? _serversHead;

    private void ShowServers()
    {
        _serversOpen = true;
        var root = new DockPanel();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var pills = new StackPanel { Orientation = Orientation.Horizontal };
        var pingBtn = Ui.Pill("пинг", () => { });
        pingBtn.Click += async (_, _) =>
        {
            var list = T.Visible.Where(n => !n.Gone).ToList();
            var done = 0;
            pingBtn.Content = $"пинг 0/{list.Count}";
            await Probe.PingAll(list, false, _ => Dispatcher.BeginInvoke(() => pingBtn.Content = $"пинг {++done}/{list.Count}"));
            T.SaveNodes();
            pingBtn.Content = "пинг";
        };
        var checkBtn = Ui.Pill("проверка", () => { });
        checkBtn.Click += async (_, _) =>
        {
            var n = T.Active ?? T.Selected;
            if (n == null) return;
            checkBtn.Content = "проверяю…";
            var b = Journal.Begin($"🩺 Проверка линии · {n.Name}");
            var (lines, verdict) = await Probe.Line(n);
            foreach (var l in lines) b.Line(l, LogKind.Parse);
            b.End(!verdict.StartsWith("TCP до") && !verdict.Contains("режут") && !verdict.Contains("молчит"), verdict);
            checkBtn.Content = "проверка";
            ShowText("Проверка линии · " + n.Name, string.Join("\n", lines) + "\n\n➜ " + verdict);
        };
        var updBtn = Ui.Pill("обновить", () => { });
        updBtn.Click += async (_, _) => { updBtn.Content = "обновляю…"; await T.RefreshSubsAsync(); updBtn.Content = "обновить"; _serversStatus = $"обновлено: {T.Nodes.Count} серверов · {DateTime.Now:HH:mm}"; RenderServers(); };
        pills.Children.Add(pingBtn); pills.Children.Add(checkBtn); pills.Children.Add(updBtn);
        DockPanel.SetDock(pills, Dock.Right);
        head.Children.Add(pills);
        head.Children.Add(Ui.Text("Серверы", 17, bold: true));
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);
        _serversHead = Ui.Text("", 12, "Gray");
        DockPanel.SetDock(_serversHead, Dock.Top);
        root.Children.Add(_serversHead);
        var sv = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        _serversList = new StackPanel();
        sv.Content = _serversList;
        root.Children.Add(sv);
        var sel = T.Selected;
        if (sel != null) _openShelves.Add(sel.Sub);
        RenderServers();
        OpenSheet(root, 0.82);
    }

    private void RenderServers()
    {
        if (_serversList == null || _serversHead == null) return;
        _serversList.Children.Clear();
        var all = T.Nodes;
        var hidden = all.Count(n => T.S.HiddenNodes.Contains(n.Key));
        var visible = T.Visible.ToList();
        var dead = visible.Where(n => n.Ping == 999 || (n.Quic() && n.SilentTries >= Node.SilentLimit && n.LastOkAt == 0)).ToList();
        var status = new StackPanel();
        if (_serversStatus.Length > 0) status.Children.Add(Ui.Text(_serversStatus, 12, "Gray"));
        var line = new WrapPanel();
        var showAll = Ui.Text($"всего {visible.Count} · {(_showDead ? "показать только рабочие" : "показать все")}", 12, "Gray");
        showAll.Cursor = Cursors.Hand; showAll.Margin = new Thickness(0, 0, 14, 0);
        showAll.MouseLeftButtonUp += (_, _) => { _showDead = !_showDead; RenderServers(); };
        line.Children.Add(showAll);
        if (dead.Count > 0)
        {
            var kill = Ui.Text($"✕ убрать мёртвые: {dead.Count}", 12, "Err");
            kill.Cursor = Cursors.Hand; kill.Margin = new Thickness(0, 0, 14, 0);
            var armed = false;
            kill.MouseLeftButtonUp += (_, _) =>
            {
                if (!armed) { armed = true; kill.Text = $"✕ точно убрать {dead.Count}? ещё раз"; return; }
                foreach (var n in dead) if (!T.S.HiddenNodes.Contains(n.Key)) T.S.HiddenNodes.Add(n.Key);
                T.S.Save(); RenderServers(); RefreshHome();
            };
            line.Children.Add(kill);
        }
        if (hidden > 0)
        {
            var back = Ui.Text($"вернуть убранные: {hidden}", 12, "Accent");
            back.Cursor = Cursors.Hand;
            back.MouseLeftButtonUp += (_, _) => { T.S.HiddenNodes.Clear(); T.S.Save(); RenderServers(); };
            line.Children.Add(back);
        }
        status.Children.Add(line);
        _serversHead.Inlines.Clear();
        _serversHead.Text = "";
        _serversList.Children.Add(status);

        if (visible.Count == 0)
        {
            _serversList.Children.Add(Ui.Hint("Серверов нет. Добавьте подписку: ＋ в шапке (из буфера) или Настройки → Подписки и конфиги."));
            return;
        }
        var selKey = T.S.SelKey;
        foreach (var shelf in visible.GroupBy(n => n.Sub.Length > 0 ? n.Sub : "Без подписки"))
        {
            var nodes = shelf.Where(n => _showDead || !dead.Contains(n)).ToList();
            var alive = shelf.Count(n => n.Ping is > 0 and < 900 || n.LastOkAt > 0);
            var hasSel = shelf.Any(n => n.Key == selKey);
            var open = _openShelves.Contains(shelf.Key);
            var url = T.S.Subs.FirstOrDefault(s => s.Name == shelf.Key)?.Url ?? "";
            if (url.Length > 0 && Subscriptions.Stubs.TryGetValue(url, out var stub))
                _serversList.Children.Add(new TextBlock { Text = $"⚠ {stub} — ноды ниже старые", Foreground = Theme.B("Warn"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 8, 4, 0) });
            var hdr = new DockPanel { Margin = new Thickness(0, 10, 0, 4), Background = Brushes.Transparent, Cursor = Cursors.Hand };
            var right = Ui.Text($"{(hasSel ? "выбран · " : "")}{alive} / {shelf.Count()}", 12, "Gray", wrap: false);
            DockPanel.SetDock(right, Dock.Right);
            hdr.Children.Add(right);
            hdr.Children.Add(Ui.Text($"{(open ? "▾" : "▸")}  {shelf.Key}", 14, bold: true, wrap: false));
            var key = shelf.Key;
            hdr.MouseLeftButtonUp += (_, _) => { if (!_openShelves.Remove(key)) _openShelves.Add(key); RenderServers(); };
            _serversList.Children.Add(hdr);
            if (!open) continue;
            foreach (var n in nodes) _serversList.Children.Add(NodeRow(n, n.Key == selKey));
        }
    }

    private FrameworkElement NodeRow(Node n, bool selected)
    {
        var b = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 8, 6, 8), Margin = new Thickness(0, 2, 0, 2), Cursor = Cursors.Hand };
        if (selected) b.SetResourceReference(Border.BackgroundProperty, "AccentSel");
        else b.Background = Brushes.Transparent;
        var g = new Grid();
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel();
        var name = Ui.Text(n.Name, 16);
        name.MaxHeight = 19 * 3; name.LineHeight = 19;
        left.Children.Add(name);
        var details = new List<string> { n.Badge(), n.Addr };
        if (n.Raw.Length > 0) details.Insert(0, "⚖ группа");
        if (n.Wl) details.Add("АВАРИЙНАЯ");
        else if (n.WhitelistNative()) details.Add($"маскируется под {(n.Sni.Length > 0 ? n.Sni : n.Host)}");
        else if (n.Frontable() && T.S.WlMode) details.Add("прикрытие возможно");
        if (n.Gone) details.Add("нет в свежей выдаче");
        if (n.Quic() && n.SilentTries > 0 && n.Ping <= 0) details.Add($"молчит {n.SilentTries}-й замер");
        if (!n.Supported()) details.Add("транспорт не поддерживается");
        left.Children.Add(Ui.Text(string.Join(" · ", details), 12, "Gray"));
        g.Children.Add(left);
        var ping = new TextBlock { Text = n.PingText(), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) };
        ping.Foreground = new SolidColorBrush(n.Ping is > 0 and < 900 ? Ui.PingColor(n.Ping) : n.LastOkAt > 0 ? Theme.Col("Accent") : n.PingText() == "…" ? Theme.Col("Gray") : Theme.C("#E0483C"));
        Grid.SetColumn(ping, 1);
        g.Children.Add(ping);
        var x = new Button { Content = "✕", Width = 28, Height = 28, Margin = new Thickness(2, 0, 0, 0), Cursor = Cursors.Hand, ToolTip = "Убрать ноду" };
        x.Template = XTemplate();
        x.Click += (_, e) =>
        {
            e.Handled = true;
            if (!T.S.HiddenNodes.Contains(n.Key)) T.S.HiddenNodes.Add(n.Key);
            T.S.Save(); RenderServers();
        };
        Grid.SetColumn(x, 2);
        g.Children.Add(x);
        b.Child = g;
        b.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && FindParent<Button>(d) != null) return;
            T.Select(n);
            RenderServers(); RefreshHome();
            Toast(T.On ? $"Переключаюсь на «{n.Name}»" : $"Выбрана «{n.Name}»");
        };
        b.MouseRightButtonUp += (_, _) => ShowLabels(n);
        return b;
    }

    private static ControlTemplate XTemplate()
    {
        var t = new ControlTemplate(typeof(Button));
        var bd = new FrameworkElementFactory(typeof(Border));
        bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
        bd.SetResourceReference(Border.BackgroundProperty, "ErrSoft");
        var tb = new FrameworkElementFactory(typeof(TextBlock));
        tb.SetValue(TextBlock.TextProperty, "✕");
        tb.SetResourceReference(TextBlock.ForegroundProperty, "Err");
        tb.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        tb.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        bd.AppendChild(tb);
        t.VisualTree = bd;
        return t;
    }

    private static T? FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null) { if (d is T t) return t; d = VisualTreeHelper.GetParent(d); }
        return null;
    }

    // Метки ноды («🤖 AI», «🎬 Видео», «🎮 Игры») — ставит человек (правый клик).
    private void ShowLabels(Node n)
    {
        var all = new[] { "🤖 AI", "🎬 Видео", "🎮 Игры", "🏦 Банки", "⚡ Быстрая", "🛟 Запасная" };
        T.S.NodeLabels.TryGetValue(n.Name, out var cur);
        cur ??= new List<string>();
        var wrap = new WrapPanel();
        foreach (var l in all)
        {
            var chip = new ToggleButton { Content = l, IsChecked = cur.Contains(l) };
            chip.SetResourceReference(StyleProperty, "Chip");
            chip.Click += (_, _) =>
            {
                if (chip.IsChecked == true) { if (!cur.Contains(l)) cur.Add(l); } else cur.Remove(l);
                T.S.NodeLabels[n.Name] = cur;
                if (cur.Count == 0) T.S.NodeLabels.Remove(n.Name);
                T.S.Save(); RefreshHome();
            };
            wrap.Children.Add(chip);
        }
        OpenSheet(Ui.Stack(Ui.Text("Метки · " + n.Name, 17, bold: true), Ui.Hint("Метки видны на главной под именем ноды."), wrap,
            Ui.Row(Ui.Btn("ГОТОВО", () => { if (_serversList != null) ShowServers(); else CloseSheet(); }))));
    }

    // ------------------------------------------------------------ AWG
    private void ShowAwgPicker()
    {
        var sp = new StackPanel();
        sp.Children.Add(Ui.Text("Профили AmneziaWG", 17, bold: true));
        if (T.Awg.Count == 0) sp.Children.Add(Ui.Hint("Профилей нет: скопируйте .conf или vpn:// и нажмите ＋ в шапке."));
        for (var i = 0; i < T.Awg.Count; i++)
        {
            var p = T.Awg[i];
            var idx = i;
            var rb = Ui.Mode("awg", p.Name, $"{p.Badge()} · {p.EndpointHost}:{p.EndpointPort}" + (p.Ping > 0 ? $" · {p.Ping} мс" : ""), i == T.S.SelAwg, () => { T.SelectAwg(idx); RefreshHome(); });
            sp.Children.Add(rb);
        }
        sp.Children.Add(Ui.Row(Ui.Btn("ГОТОВО", CloseSheet)));
        OpenSheet(new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
    }

    // ------------------------------------------------------------ режимы
    private void ShowModes()
    {
        var s = T.S;
        var sp = new StackPanel();
        sp.Children.Add(Ui.Text("Режимы", 17, bold: true));
        sp.Children.Add(Ui.Group("ЯДРО ТУННЕЛЯ"));
        sp.Children.Add(Ui.Choice("", new[] { ("auto", "Авто"), ("singbox", "sing-box"), ("xray", "Xray") }, s.CoreChoice, v =>
        {
            s.CoreChoice = v; s.Save();
            if (T.On) _ = T.ReconnectAsync("смена ядра");
        }));
        sp.Children.Add(Ui.Hint("Авто выбирает по транспорту ноды: XHTTP и mKCP — только Xray."));
        sp.Children.Add(Ui.Group("КАК ПОДНИМАТЬ НОДУ"));
        void Pick(string m) { s.TunnelMode = m; s.Save(); if (T.On) _ = T.ReconnectAsync("смена режима"); RefreshHome(); }
        sp.Children.Add(Ui.Mode("tm", "TUN + прокси", "весь компьютер через туннель, рядом SOCKS5/HTTP на 127.0.0.1:2080", s.TunnelMode == "tun+proxy", () => Pick("tun+proxy")));
        sp.Children.Add(Ui.Mode("tm", "Только TUN", "весь компьютер через туннель (wintun), без локального прокси", s.TunnelMode == "tun", () => Pick("tun")));
        sp.Children.Add(Ui.Mode("tm", "Только прокси", "без TUN: системный прокси Windows или ручная настройка программ", s.TunnelMode == "proxy", () => Pick("proxy")));
        sp.Children.Add(Ui.Group("ЧТО ВКЛЮЧЕНО"));
        sp.Children.Add(Ui.Toggle("VPN — сервер из списка, меняет IP", s.VpnOn, v => { s.VpnOn = v || !s.DpiOn; s.Save(); RefreshHome(); }));
        sp.Children.Add(Ui.Toggle("DPI-щит zapret2 — обход без VPN (WinDivert)", s.DpiOn, v => { s.DpiOn = v; if (!v && !s.VpnOn) s.VpnOn = true; s.Save(); RefreshHome(); }));
        sp.Children.Add(Ui.Row(Ui.Btn("ГОТОВО", CloseSheet)));
        OpenSheet(new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
    }

    // ------------------------------------------------------------ надпись
    private void ShowTitleDialog()
    {
        var s = T.S;
        var sp = new StackPanel();
        sp.Children.Add(Ui.Text("Надпись сверху", 17, bold: true));
        sp.Children.Add(Ui.Group("ШРИФТ"));
        var rows = new List<Border>();
        for (var i = 0; i < Theme.Fonts.Length; i++)
        {
            var (fname, family) = Theme.Fonts[i];
            var idx = i;
            var row = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 6, 12, 6), Margin = new Thickness(0, 2, 0, 2), Cursor = Cursors.Hand };
            var dp = new DockPanel();
            var lbl = Ui.Text(fname, 12, "Gray", wrap: false); lbl.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(lbl, Dock.Right); dp.Children.Add(lbl);
            dp.Children.Add(new TextBlock { Text = s.TitleText.Length > 0 ? s.TitleText : "ZEN NITRO", FontFamily = family, FontSize = 24, Foreground = Theme.B("Accent2") });
            row.Child = dp;
            rows.Add(row);
            row.MouseLeftButtonUp += (_, _) =>
            {
                s.TitleFont = idx; s.Save(); ApplyTitle();
                foreach (var r in rows) r.Background = Brushes.Transparent;
                row.SetResourceReference(Border.BackgroundProperty, "Accent2Soft");
            };
            if (i == s.TitleFont) row.SetResourceReference(Border.BackgroundProperty, "Accent2Soft");
            sp.Children.Add(row);
        }
        sp.Children.Add(Ui.Group("РАЗМЕР"));
        var slider = new Slider { Minimum = Settings.TitleMin, Maximum = Settings.TitleMax, Value = s.TitleSize, IsSnapToTickEnabled = true, TickFrequency = 1 };
        slider.ValueChanged += (_, e) => { s.TitleSize = (int)e.NewValue; ApplyTitle(); };
        sp.Children.Add(slider);
        sp.Children.Add(Ui.Group("СВОЙ ТЕКСТ"));
        var field = Ui.Field("ZEN NITRO", s.TitleText);
        field.MaxLength = 24;
        field.TextChanged += (_, _) => { s.TitleText = field.Text.Trim(); ApplyTitle(); };
        sp.Children.Add(field);
        sp.Children.Add(Ui.Row(
            Ui.Btn("СБРОСИТЬ", () => { s.TitleText = ""; s.TitleFont = 0; s.TitleSize = 30; s.Save(); ApplyTitle(); CloseSheet(); }, ghost: true),
            Ui.Btn("ГОТОВО", () => { s.Save(); CloseSheet(); })));
        OpenSheet(new ScrollViewer { Content = sp, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
    }

    // ------------------------------------------------------------ мимо туннеля
    private static readonly string[] RuApps =
    {
        "sberbankonline.exe", "sberbank.exe", "gosuslugi.exe", "yandex.exe", "browser.exe", "yandexmusic.exe", "vk.exe",
        "vkmessenger.exe", "max.exe", "1cv8.exe", "1cv8c.exe", "tinkoff.exe", "alfabank.exe", "kaspersky.exe", "avp.exe",
        "ozon.exe", "wildberries.exe", "kinopoisk.exe", "rutube.exe", "telemost.exe", "myoffice.exe"
    };

    private void ShowApps()
    {
        var s = T.S;
        var sp = new StackPanel();
        sp.Children.Add(Ui.Text("Мимо туннеля", 17, bold: true));
        sp.Children.Add(Ui.Hint("Отмеченные программы ходят в интернет напрямую — банк и госуслуги видят обычное подключение (правило process_name в sing-box)."));
        var procs = Process.GetProcesses()
            .Select(p => { try { return (name: p.ProcessName + ".exe", title: p.MainWindowTitle); } catch { return (name: "", title: ""); } })
            .Where(x => x.name.Length > 4)
            .GroupBy(x => x.name.ToLowerInvariant()).Select(g => g.OrderByDescending(x => x.title.Length).First())
            .ToList();
        var names = procs.Select(p => p.name.ToLowerInvariant()).Union(s.BypassApps.Select(a => a.ToLowerInvariant())).Union(RuApps)
            .Distinct().OrderBy(n => s.BypassApps.Contains(n, StringComparer.OrdinalIgnoreCase) ? 0 : RuApps.Contains(n) ? 1 : 2).ThenBy(n => n).ToList();
        var list = new StackPanel();
        var search = Ui.Field("Поиск программы (имя .exe)");
        var manual = Ui.Field("Добавить вручную: program.exe");
        void Render()
        {
            list.Children.Clear();
            foreach (var n in names.Where(n => search.Text.Length == 0 || n.Contains(search.Text, StringComparison.OrdinalIgnoreCase)))
            {
                var title = procs.FirstOrDefault(p => p.name.Equals(n, StringComparison.OrdinalIgnoreCase)).title ?? "";
                var label = n + (RuApps.Contains(n) ? " — российское" : title.Length > 0 ? " — " + (title.Length > 40 ? title[..40] : title) : "");
                list.Children.Add(Ui.Toggle(label, s.BypassApps.Contains(n, StringComparer.OrdinalIgnoreCase), v =>
                {
                    s.BypassApps.RemoveAll(a => a.Equals(n, StringComparison.OrdinalIgnoreCase));
                    if (v) s.BypassApps.Add(n);
                    s.Save(); RefreshHome();
                }));
            }
        }
        search.TextChanged += (_, _) => Render();
        sp.Children.Add(Ui.Row(
            Ui.Pill("все российские", () => { foreach (var a in RuApps) if (!s.BypassApps.Contains(a)) s.BypassApps.Add(a); s.Save(); Render(); RefreshHome(); }),
            Ui.Pill("снять все", () => { s.BypassApps.Clear(); s.Save(); Render(); RefreshHome(); })));
        sp.Children.Add(search);
        var sv = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = ActualHeight * 0.5 };
        sp.Children.Add(sv);
        sp.Children.Add(manual);
        sp.Children.Add(Ui.Row(
            Ui.Btn("ДОБАВИТЬ", () =>
            {
                var n = manual.Text.Trim().ToLowerInvariant();
                if (n.Length == 0) return;
                if (!n.EndsWith(".exe")) n += ".exe";
                if (!names.Contains(n)) names.Insert(0, n);
                if (!s.BypassApps.Contains(n)) s.BypassApps.Add(n);
                s.Save(); manual.Text = ""; Render(); RefreshHome();
            }, ghost: true),
            Ui.Btn("ГОТОВО", () => { CloseSheet(); if (T.On) _ = T.ReconnectAsync("список мимо туннеля"); })));
        Render();
        OpenSheet(sp, 0.86);
    }

    // ------------------------------------------------------------ текст
    public void ShowText(string title, string text)
    {
        var box = new TextBox { Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, FontFamily = Ui.Mono, FontSize = 12, BorderThickness = new Thickness(0), Background = Brushes.Transparent };
        box.SetResourceReference(ForegroundProperty, "TermAnswer");
        var sv = new ScrollViewer { Content = box, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = ActualHeight * 0.6 };
        var frame = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(10), Child = sv };
        frame.SetResourceReference(Border.BackgroundProperty, "LogBg");
        OpenSheet(Ui.Stack(Ui.Text(title, 17, bold: true), new Border { Height = 8 }, frame,
            Ui.Row(Ui.Btn("КОПИРОВАТЬ", () => { try { Clipboard.SetText(text); } catch { } }, ghost: true), Ui.Btn("ГОТОВО", CloseSheet))));
    }
}
