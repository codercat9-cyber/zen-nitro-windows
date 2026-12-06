using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using ZenNitro.Core;

namespace ZenNitro.App;

public partial class App : Application
{
    private Mutex? _single;
    private EventWaitHandle? _show;
    public static bool Autostart { get; private set; }
    public static Tray? TrayIcon { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        // Один экземпляр: второй запуск просто показывает окно первого.
        _single = new Mutex(true, @"Global\ZenNitroWindows", out var first);
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Global\ZenNitroWindowsShow");
        if (!first)
        {
            _show.Set();
            Shutdown();
            return;
        }
        Autostart = e.Args.Contains("--autostart");

        DispatcherUnhandledException += (_, a) =>
        {
            Journal.Error("Сбой интерфейса: " + a.Exception);
            WriteCrash(a.Exception);
            a.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => WriteCrash(a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) =>
        {
            a.SetObserved();
            // Прерванный ввод/вывод при гашении ядра и отменённые задачи — норма,
            // не сбой (журнал 20.11: 22 таких строки за вечер засоряли разбор).
            var b = a.Exception.GetBaseException();
            if (b is OperationCanceledException or System.IO.IOException or ObjectDisposedException) return;
            Journal.Warn("Фоновая задача: " + b.Message);
        };

        base.OnStartup(e);
        Tunnel.I.Init();
        Theme.Apply(Tunnel.I.S.ThemeId);

        var w = new MainWindow();
        MainWindow = w;
        TrayIcon = new Tray(w);
        if (!(Autostart && Tunnel.I.S.StartMinimized)) w.Show();

        // Сигнал «покажись» от второго запуска.
        var t = new Thread(() =>
        {
            while (_show.WaitOne())
                Dispatcher.Invoke(() => w.ShowFromTray());
        }) { IsBackground = true, Name = "single-instance" };
        t.Start();
    }

    public static void Quit()
    {
        try { Tunnel.I.Shutdown(); } catch { }
        TrayIcon?.Dispose();
        Current.Shutdown();
    }

    private static void WriteCrash(Exception? ex)
    {
        if (ex == null) return;
        try
        {
            Directory.CreateDirectory(Paths.JournalDir);
            File.AppendAllText(Path.Combine(Paths.JournalDir, "crash.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {ex}\n\n");
        }
        catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try { Tunnel.I.Shutdown(); } catch { }
        base.OnExit(e);
    }

    public static void OpenPath(string p)
    {
        try { Process.Start(new ProcessStartInfo(p) { UseShellExecute = true }); } catch { }
    }
}
