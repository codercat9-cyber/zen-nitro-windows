using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using ZenNitro.Core;

namespace ZenNitro.App;

public partial class MainWindow : Window
{
    private Tunnel T => Tunnel.I;
    private bool _quitting;

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => DarkTitle();
        Ring.Clicked += OnRing;
        T.Changed += () => Dispatcher.BeginInvoke(RefreshHome);
        T.NodesChanged += () => Dispatcher.BeginInvoke(() => { RefreshHome(); if (_serversOpen) RenderServers(); });
        InitJournal();
        ApplyTitle();
        RefreshHome();
        Loaded += async (_, _) =>
        {
            if (T.Nodes.Count == 0 && T.S.Subs.Count > 0) await T.RefreshSubsAsync();
            else if (T.Nodes.Count > 0) _ = T.PingAllAsync();
            if (App.Autostart && (T.Selected != null || T.Awg.Count > 0)) await T.ConnectAsync();
        };
    }

    // Тёмная системная рамка в цвет фона темы.
    private void DarkTitle()
    {
        try
        {
            var h = new WindowInteropHelper(this).Handle;
            var on = 1;
            DwmSetWindowAttribute(h, 20, ref on, 4);
            var c = Theme.Col("Bg");
            var bgr = c.R | (c.G << 8) | (c.B << 16);
            DwmSetWindowAttribute(h, 35, ref bgr, 4);
        }
        catch { }
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Topmost = true; Topmost = false;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_quitting && T.S.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            App.TrayIcon?.Balloon("ZEN NITRO", T.On ? "Туннель работает в трее" : "Свёрнут в трей");
            return;
        }
        base.OnClosing(e);
        App.Quit();
    }

    public void QuitFromMenu() { _quitting = true; Close(); }

    // ------------------------------------------------------------ шапка
    public void ApplyTitle()
    {
        var s = T.S;
        TitleText.Text = s.TitleText.Length > 0 ? s.TitleText : "ZEN NITRO";
        TitleText.FontFamily = Theme.Fonts[Math.Clamp(s.TitleFont, 0, Theme.Fonts.Length - 1)].family;
        TitleText.FontSize = Math.Clamp(s.TitleSize, Settings.TitleMin, Settings.TitleMax);
    }

    private async void OnRefresh(object sender, RoutedEventArgs e)
    {
        var spin = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever };
        RefreshRot.BeginAnimation(RotateTransform.AngleProperty, spin);
        BtnRefresh.SetResourceReference(ForegroundProperty, "Accent");
        try { await T.RefreshSubsAsync(); }
        finally
        {
            RefreshRot.BeginAnimation(RotateTransform.AngleProperty, null);
            BtnRefresh.SetResourceReference(ForegroundProperty, "Gray");
        }
    }

    private async void OnPaste(object sender, RoutedEventArgs e)
    {
        string text;
        try { text = Clipboard.GetText(); } catch { text = ""; }
        if (text.Trim().Length == 0) { Toast("В буфере пусто"); return; }
        var r = T.AddFromText(text);
        Journal.Event("➕ Из буфера: " + r);
        Toast("Добавлено: " + r);
        await T.RefreshSubsAsync();
    }

    private void OnTitle(object sender, System.Windows.Input.MouseButtonEventArgs e) => ShowTitleDialog();
    private void OnModes(object sender, RoutedEventArgs e) => ShowModes();

    // ------------------------------------------------------------ навигация
    private void OnNav(object sender, RoutedEventArgs e)
    {
        // Срабатывает ещё внутри InitializeComponent (IsChecked в разметке) — панелей пока нет.
        if (HomePanel == null || SettingsPanel == null || LogPanel == null || NavHome == null || NavSettings == null || NavLog == null) return;
        HomePanel.Visibility = NavHome.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsPanel.Visibility = NavSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        LogPanel.Visibility = NavLog.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (NavSettings.IsChecked == true) BuildSettings();
        if (NavLog.IsChecked == true) ScrollLogToEnd();
        PaintNav();
    }

    private void PaintNav()
    {
        if (NavHome == null || NavSettings == null || NavLog == null) return;
        var on = T.State == TunnelState.Connected ? "Accent2" : "Accent";
        foreach (var rb in new[] { NavHome, NavSettings, NavLog })
            rb.SetResourceReference(ForegroundProperty, rb.IsChecked == true ? on : "Gray");
    }

    // ------------------------------------------------------------ главная
    // Кольцо: подключить / отключить. «Отключить» срабатывает сразу, даже
    // посреди подключения (отмена каскада). Двойной клик не плодит запросов.
    private long _ringAt;
    private async void OnRing()
    {
        var now = Environment.TickCount64;
        if (now - _ringAt < 450) return;
        _ringAt = now;
        try
        {
            if (T.On) await T.DisconnectAsync();
            else await T.ConnectAsync();
        }
        catch (Exception ex) { Journal.Error("Кнопка подключения: " + ex.Message); }
    }

    public void RefreshHome()
    {
        var s = T.S;
        var accent = Theme.Col("Accent"); var accent2 = Theme.Col("Accent2");
        var warn = Theme.B("Warn"); var white = Theme.B("Text"); var a2 = Theme.B("Accent2");
        switch (T.State)
        {
            case TunnelState.Off: Ring.SetState(accent, false, "Подключиться", white, false, false); break;
            case TunnelState.Connecting: Ring.SetState(accent2, true, "Подключение…", white, true, false); break;
            case TunnelState.Connected: Ring.SetState(accent2, false, "Подключено", a2, false, false); break;
            case TunnelState.Reconnecting: Ring.SetState(accent2, false, "Переподключаюсь…", warn, true, true); break;
            case TunnelState.ChannelLost: Ring.SetState(accent2, false, "Связь пропала…", warn, false, false); break;
            case TunnelState.NoNet: Ring.SetState(accent, false, "Нет сети", warn, false, false); break;
            case TunnelState.Dead: Ring.SetState(accent, false, "Нет связи", warn, false, false); break;
        }
        if (T.Stage == "Отключаю…" && T.State != TunnelState.Off) Ring.SetState(accent, false, "Отключаю…", white, true, true);

        // Строка состояния.
        if (T.Blocked)
        {
            StatusIcon.Text = ""; StatusIcon.SetResourceReference(TextBlock.ForegroundProperty, "Accent2");
            StatusText.Text = "Трафик заблокирован — туннель лежит"; StatusText.SetResourceReference(TextBlock.ForegroundProperty, "Accent2");
        }
        else if (T.State is TunnelState.Connecting or TunnelState.Reconnecting)
        {
            StatusIcon.Text = ""; StatusIcon.SetResourceReference(TextBlock.ForegroundProperty, "Gray");
            StatusText.Text = T.Stage.Length > 0 ? T.Stage : "Жду ответа сервера…"; StatusText.SetResourceReference(TextBlock.ForegroundProperty, "Gray");
        }
        else if (T.State is TunnelState.Connected or TunnelState.ChannelLost)
        {
            StatusIcon.Text = ""; StatusIcon.SetResourceReference(TextBlock.ForegroundProperty, "Accent2");
            StatusText.Text = $"↓ {Terminal.Fmt(T.Down)}    ↑ {Terminal.Fmt(T.Up)}    {(T.Ping > 0 ? T.Ping + " мс" : "")}";
            StatusText.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        }
        else
        {
            StatusIcon.Text = ""; StatusIcon.SetResourceReference(TextBlock.ForegroundProperty, "Gray");
            StatusText.Text = T.ModeText(); StatusText.SetResourceReference(TextBlock.ForegroundProperty, "Gray");
        }
        ExitText.Text = T.State == TunnelState.Connected && T.ExitPlace.Length > 0 ? $"🌍 {T.ExitPlace} · {T.ExitIp}{(T.WarpLive ? " · WARP ✓" : "")}" : "";
        var thought = s.NeuroOn && T.On ? T.Neuro.LastThought : "";
        NeuroText.Text = thought.Length > 0 ? "🧠 " + thought : "";
        NeuroText.Visibility = thought.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var stubs = Subscriptions.Stubs.Values.FirstOrDefault();
        Banner.Text = stubs != null ? "⚠ Панель подписки: " + stubs : "";
        Banner.Visibility = stubs != null ? Visibility.Visible : Visibility.Collapsed;

        BtnModeRules.IsChecked = s.Geo;
        BtnModeGlobal.IsChecked = !s.Geo;
        ChipApps.Content = $"{s.BypassApps.Count} прил.";
        ChipApps.IsChecked = s.BypassApps.Count > 0;
        ChipWarp.IsChecked = T.WarpOn;
        ChipWarp.Content = !T.WarpOn ? "☁ WARP" : T.WarpLive ? (s.WarpAll ? "☁ WARP · весь ✓" : "☁ WARP · ИИ ✓") : (s.WarpAll ? "☁ WARP · весь" : "☁ WARP · ИИ");
        ChipNeuro.IsChecked = s.NeuroOn;

        // Шторка с выбранным сервером.
        NodeLabels.Children.Clear();
        if (s.Engine == 2)
        {
            NodeName.Text = "Через телефон (USB/Wi-Fi)";
            NodeSub.Text = $"SOCKS5 {s.PhoneHost}:{s.PhonePort} · {(s.PhonePass.Length > 0 ? "с паролем" : "пароль не задан")}";
        }
        else if (s.Engine == 1)
        {
            var p = T.Awg.Count > 0 ? T.Awg[Math.Clamp(s.SelAwg, 0, T.Awg.Count - 1)] : null;
            NodeName.Text = p?.Name ?? "Профиля AWG нет";
            NodeSub.Text = p == null ? "добавьте .conf или vpn:// через ＋" : $"{p.Badge()} | {p.EndpointHost}";
        }
        else
        {
            var n = T.Active ?? T.Selected;
            NodeName.Text = n?.Name ?? "Сервер не выбран";
            NodeSub.Text = n == null ? "добавьте подписку через ＋ или в настройках" : $"{n.Badge()} | {n.Addr}" + (n.Sni.Length > 0 && n.Sni != n.Addr ? $" · {n.Sni}" : "");
            if (n != null && s.NodeLabels.TryGetValue(n.Name, out var labels))
                foreach (var l in labels)
                {
                    var chip = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 6, 0) };
                    chip.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
                    chip.Child = Ui.Text(l, 11, "Accent");
                    NodeLabels.Children.Add(chip);
                }
        }
        PaintNav();
    }

    private void OnModeRules(object sender, RoutedEventArgs e)
    {
        T.S.Geo = true; T.S.Save();
        RefreshHome();
        Toast("«Правила»: российские сервисы и программы-исключения — мимо туннеля");
        if (T.On) _ = T.ReconnectAsync("режим: Правила");
    }

    private void OnModeGlobal(object sender, RoutedEventArgs e)
    {
        T.S.Geo = false; T.S.Save();
        RefreshHome();
        Toast("«Глобально»: весь интернет уходит в туннель, без исключений");
        if (T.On) _ = T.ReconnectAsync("режим: Глобально");
    }

    // WARP одной кнопкой: аккаунт регистрируется сам, ИИ идут через WARP.
    private async void OnChipWarp(object sender, RoutedEventArgs e)
    {
        var on = ChipWarp.IsChecked == true;
        ChipWarp.IsEnabled = false;
        if (on && T.WarpAcc is not { Valid: true }) Toast("Регистрирую WARP…");
        try
        {
            var ok = await T.ToggleWarpAsync(on);
            Toast(!ok ? "WARP не зарегистрировался — причина в журнале" : on ? "ИИ-сервисы пойдут через ноду → WARP" : "WARP выключен");
        }
        finally { ChipWarp.IsEnabled = true; RefreshHome(); }
    }

    private void OnChipNeuro(object sender, RoutedEventArgs e)
    {
        T.S.NeuroOn = ChipNeuro.IsChecked == true; T.S.Save();
        Toast(T.S.NeuroOn ? "ZEN NEURO на линии: следит за каналом и лечит сама" : "ZEN NEURO выключена — работает обычный сторож");
        RefreshHome();
    }

    private void OnApps(object sender, RoutedEventArgs e) { ChipApps.IsChecked = T.S.BypassApps.Count > 0; ShowApps(); }
    private void OnServers(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (T.S.Engine == 2) { NavSettings.IsChecked = true; Toast("Настройки телефона — в «Ядро туннеля»"); }
        else if (T.S.Engine == 1) ShowAwgPicker();
        else ShowServers();
    }

    // ------------------------------------------------------------ всплывашка
    public void Toast(string text)
    {
        var b = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(20, 0, 20, 70), VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
        b.SetResourceReference(Border.BackgroundProperty, "Card");
        b.SetResourceReference(Border.BorderBrushProperty, "AccentBorder");
        b.BorderThickness = new Thickness(1);
        b.Child = Ui.Text(text, 13);
        Grid.SetRowSpan(b, 3);
        var root = (Grid)Content;
        root.Children.Add(b);
        var fade = new DoubleAnimation(1, 0, TimeSpan.FromSeconds(0.6)) { BeginTime = TimeSpan.FromSeconds(2.6) };
        fade.Completed += (_, _) => root.Children.Remove(b);
        b.BeginAnimation(OpacityProperty, fade);
    }
}
