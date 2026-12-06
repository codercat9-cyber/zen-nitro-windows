using ZenNitro.Core;
using WinForms = System.Windows.Forms;

namespace ZenNitro.App;

// Значок в трее — аналог плитки в шторке Android и уведомления туннеля:
// подключить/отключить, метка в журнале (★★★), открыть, выход.
public sealed class Tray : IDisposable
{
    private readonly WinForms.NotifyIcon _icon;
    private readonly WinForms.ToolStripMenuItem _toggle;
    private readonly MainWindow _w;

    public Tray(MainWindow w)
    {
        _w = w;
        var res = System.Windows.Application.GetResourceStream(new Uri("pack://application:,,,/Assets/icon.ico"))!;
        _icon = new WinForms.NotifyIcon { Icon = new System.Drawing.Icon(res.Stream), Visible = true, Text = "ZEN NITRO" };
        var menu = new WinForms.ContextMenuStrip();
        _toggle = new WinForms.ToolStripMenuItem("Подключить", null, async (_, _) =>
        {
            if (Tunnel.I.On) await Tunnel.I.DisconnectAsync(); else await Tunnel.I.ConnectAsync();
        });
        menu.Items.Add(_toggle);
        menu.Items.Add(new WinForms.ToolStripMenuItem("Метка в журнале ★★★", null, (_, _) => Journal.Event("★★★ Метка пользователя")));
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add(new WinForms.ToolStripMenuItem("Открыть", null, (_, _) => _w.ShowFromTray()));
        menu.Items.Add(new WinForms.ToolStripMenuItem("Выход", null, (_, _) => App.Quit()));
        _icon.ContextMenuStrip = menu;
        _icon.MouseClick += (_, e) => { if (e.Button == WinForms.MouseButtons.Left) _w.ShowFromTray(); };
        Tunnel.I.Changed += OnChanged;
        Update();
    }

    private void OnChanged() => System.Windows.Application.Current?.Dispatcher.BeginInvoke(Update);

    private void Update()
    {
        var t = Tunnel.I;
        var name = t.Active?.Name ?? t.ActiveAwg?.Name ?? "";
        var state = t.State switch
        {
            TunnelState.Connected => "Подключено",
            TunnelState.Connecting => "Подключение…",
            TunnelState.Reconnecting => "Переподключаюсь…",
            TunnelState.ChannelLost => "Связь пропала…",
            TunnelState.NoNet => "Нет сети",
            TunnelState.Dead => "Нет связи",
            _ => "Отключено"
        };
        var text = $"ZEN NITRO · {state}" + (name.Length > 0 ? $"\n{name}" : "") +
                   (t.State == TunnelState.Connected ? $"\n↓ {Terminal.Fmt(t.Down)} ↑ {Terminal.Fmt(t.Up)}" : "");
        try
        {
            _icon.Text = text.Length > 127 ? text[..127] : text;
            _toggle.Text = t.On ? "Отключить" : "Подключить";
        }
        catch { }
    }

    public void Balloon(string title, string text)
    {
        try { _icon.ShowBalloonTip(3000, title, text, WinForms.ToolTipIcon.None); } catch { }
    }

    public void Dispose()
    {
        Tunnel.I.Changed -= OnChanged;
        _icon.Visible = false;
        _icon.Dispose();
    }
}
