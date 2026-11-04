using System;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace StayLive;

public partial class App : Application
{
    const string MutexName = @"Local\StayLive.Windows";
    const string ShowEventName = @"Local\StayLive.Windows.Show";
    const string QuitEventName = @"Local\StayLive.Windows.Quit";

    Mutex? mutex;
    EventWaitHandle? showEvent, quitEvent;
    WF.NotifyIcon? tray;
    WF.ToolStripMenuItem? pauseItem;
    HwndSource? messageWindow;
    MainWindow? main;

    internal Settings Settings { get; private set; } = new();
    internal Library Library { get; } = new();
    internal DesktopHost Desktop { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, ex) => { Log.Write($"unhandled: {ex.Exception}"); ex.Handled = true; };
        AppPaths.Ensure();
        Settings = Settings.Load();

        var arg = e.Args.FirstOrDefault()?.Trim().ToLowerInvariant() ?? "";
        if (arg.StartsWith("/s"))
        {
            ScreenSaverMode.Run(Settings, Library);
            return;
        }
        if (arg.StartsWith("/p")) { Shutdown(); return; }
        if (arg == "--uninstall")
        {
            try { EventWaitHandle.OpenExisting(QuitEventName).Set(); } catch { }
            SystemIntegration.Uninstall();
            Shutdown();
            return;
        }

        mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
            Shutdown();
            return;
        }
        showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        quitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, QuitEventName);
        ThreadPool.RegisterWaitForSingleObject(showEvent, (_, _) => Dispatcher.BeginInvoke(ShowMain), null, -1, false);
        ThreadPool.RegisterWaitForSingleObject(quitEvent, (_, _) => Dispatcher.BeginInvoke(Quit), null, -1, false);

        Log.Write($"start {Environment.ProcessPath} args={string.Join(' ', e.Args)} os={Environment.OSVersion}");
        Library.Load();
        Desktop = new DesktopHost(Settings, Library);
        Desktop.StateChanged += UpdateTray;

        if (!Settings.DidConfigureStartup)
        {
            Settings.DidConfigureStartup = true;
            Settings.Save();
            try { SystemIntegration.StartsWithWindows = true; } catch (Exception ex) { Log.Write($"startup registration failed: {ex.Message}"); }
        }
        SystemIntegration.RefreshScreenSaverCopy();

        CreateTray();
        CreateMessageWindow();
        Desktop.Rebuild();

        if (arg != "--background") ShowMain();
    }

    void CreateMessageWindow()
    {
        uint taskbarCreated = Native.RegisterWindowMessage("TaskbarCreated");
        messageWindow = new HwndSource(new HwndSourceParameters("StayLive.Messages") { Width = 0, Height = 0, WindowStyle = 0 });
        messageWindow.AddHook((IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
        {
            if (msg == (int)taskbarCreated)
            {
                Log.Write("explorer restarted, reattaching");
                Desktop.ScheduleRebuild();
            }
            return IntPtr.Zero;
        });
    }

    void CreateTray()
    {
        System.Drawing.Icon icon;
        try { icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!) ?? System.Drawing.SystemIcons.Application; }
        catch { icon = System.Drawing.SystemIcons.Application; }

        var menu = new WF.ContextMenuStrip();
        menu.Items.Add("Open StayLive", null, (_, _) => ShowMain());
        pauseItem = new WF.ToolStripMenuItem("Pause", null, (_, _) => Desktop.SetUserPaused(!Settings.UserPaused));
        menu.Items.Add(pauseItem);
        menu.Items.Add(new WF.ToolStripSeparator());
        menu.Items.Add("Quit StayLive", null, (_, _) => Quit());

        tray = new WF.NotifyIcon { Icon = icon, Text = "StayLive", ContextMenuStrip = menu, Visible = true };
        tray.MouseClick += (_, ev) => { if (ev.Button == WF.MouseButtons.Left) ShowMain(); };
        UpdateTray();
    }

    void UpdateTray()
    {
        if (pauseItem != null) pauseItem.Text = Settings.UserPaused ? "Resume" : "Pause";
        if (tray != null)
        {
            var name = Desktop.Current?.Name ?? "No wallpaper";
            var text = $"StayLive · {name}";
            tray.Text = text.Length > 63 ? text[..63] : text;
        }
        main?.RefreshStatus();
    }

    internal void ShowMain()
    {
        if (main == null)
        {
            main = new MainWindow(this);
            main.Closed += (_, _) => main = null;
        }
        main.Show();
        if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
        main.Activate();
    }

    internal void MainHidden()
    {
        if (Settings.DidShowTrayHint || tray == null) return;
        Settings.DidShowTrayHint = true;
        Settings.Save();
        tray.ShowBalloonTip(4000, "StayLive is still running", "Your wallpaper keeps playing. Find StayLive in the system tray.", WF.ToolTipIcon.None);
    }

    internal void Quit()
    {
        Desktop?.TearDown();
        if (tray != null) { tray.Visible = false; tray.Dispose(); }
        messageWindow?.Dispose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (tray != null) tray.Visible = false;
        mutex?.Dispose();
        base.OnExit(e);
    }
}
