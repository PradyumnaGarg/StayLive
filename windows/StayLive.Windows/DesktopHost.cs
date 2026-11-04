using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using WF = System.Windows.Forms;

namespace StayLive;

sealed class DesktopWindow : Window
{
    public WallpaperView View { get; }
    public System.Drawing.Rectangle Bounds { get; }
    public bool IsPrimary { get; }

    public DesktopWindow(WallpaperView view, WF.Screen screen)
    {
        View = view;
        Bounds = screen.Bounds;
        IsPrimary = screen.Primary;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        Background = System.Windows.Media.Brushes.Black;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Title = "StayLive Desktop";
        Content = view;
    }
}

sealed class DesktopHost
{
    readonly Settings settings;
    readonly Library library;
    readonly List<DesktopWindow> windows = new();
    readonly DispatcherTimer monitor;
    readonly DispatcherTimer rebuildDebounce;
    bool sessionLocked;
    readonly HashSet<string> ignoredClasses = new()
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow",
        "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland", "XamlExplorerHostIslandWindow",
    };

    public event Action? StateChanged;

    public DesktopHost(Settings settings, Library library)
    {
        this.settings = settings;
        this.library = library;
        monitor = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        monitor.Tick += (_, _) => UpdatePlayback();
        rebuildDebounce = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        rebuildDebounce.Tick += (_, _) => { rebuildDebounce.Stop(); Rebuild(); };

        SystemEvents.SessionSwitch += (_, e) =>
        {
            if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
                sessionLocked = true;
            else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect)
                sessionLocked = false;
            Dispatch(UpdatePlayback);
        };
        SystemEvents.PowerModeChanged += (_, _) => Dispatch(UpdatePlayback);
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatch(ScheduleRebuild);
    }

    static void Dispatch(Action action) => Application.Current?.Dispatcher.BeginInvoke(action);

    public Wallpaper? Current => library.Item(settings.DesktopId);
    public int DisplayCount => windows.Count;
    public bool UserPaused => settings.UserPaused;
    public bool IsPlaying => windows.Count > 0 && !settings.UserPaused && windows.Any(w => playingState.TryGetValue(w, out var p) && p);
    readonly Dictionary<DesktopWindow, bool> playingState = new();
    public string PauseReason { get; private set; } = "";

    public void Apply(Wallpaper? wallpaper)
    {
        settings.DesktopId = wallpaper?.Id;
        settings.Save();
        Rebuild();
    }

    public void SetUserPaused(bool paused)
    {
        settings.UserPaused = paused;
        settings.Save();
        UpdatePlayback();
    }

    public void ApplyAudio()
    {
        foreach (var w in windows) w.View.SetAudio(settings.SoundEnabled && w.IsPrimary, settings.Volume);
    }

    public void ScheduleRebuild()
    {
        rebuildDebounce.Stop();
        rebuildDebounce.Start();
    }

    public void Rebuild()
    {
        TearDown();
        var wallpaper = Current;
        if (wallpaper == null) { StateChanged?.Invoke(); return; }

        var (parent, mode) = FindDesktopLayer();
        Log.Write($"rebuild: {wallpaper.Name} on {WF.Screen.AllScreens.Length} screen(s), parent=0x{parent.ToInt64():X} mode={mode}");
        if (parent == IntPtr.Zero) { StateChanged?.Invoke(); return; }

        foreach (var screen in WF.Screen.AllScreens)
        {
            var view = new WallpaperView(wallpaper, wallpaper.IsBuiltIn ? null : library.VideoPath(wallpaper),
                settings.SoundEnabled && screen.Primary, settings.Volume);
            var win = new DesktopWindow(view, screen);
            try
            {
                Attach(win, parent, mode);
                windows.Add(win);
                playingState[win] = false;
            }
            catch (Exception e)
            {
                Log.Write($"attach failed: {e}");
                view.Close();
                win.Close();
            }
        }
        monitor.Start();
        UpdatePlayback();
    }

    public void TearDown()
    {
        monitor.Stop();
        foreach (var w in windows)
        {
            w.View.Close();
            try { w.Close(); } catch { }
        }
        windows.Clear();
        playingState.Clear();
    }

    (IntPtr parent, string mode) FindDesktopLayer()
    {
        var progman = Native.FindWindow("Progman", null);
        if (progman == IntPtr.Zero) return (IntPtr.Zero, "none");
        Native.SendMessageTimeout(progman, 0x052C, new IntPtr(0xD), new IntPtr(0x1), Native.SMTO_NORMAL, 1000, out _);
        Native.SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, Native.SMTO_NORMAL, 1000, out _);

        var defViewInProgman = Native.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        var childWorker = Native.FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);

        var topWorker = IntPtr.Zero;
        Native.EnumWindows((top, _) =>
        {
            if (Native.FindWindowEx(top, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
            {
                var next = Native.FindWindowEx(IntPtr.Zero, top, "WorkerW", null);
                if (next != IntPtr.Zero) topWorker = next;
            }
            return true;
        }, IntPtr.Zero);

        Log.Write($"layers: progman=0x{progman.ToInt64():X} defViewInProgman=0x{defViewInProgman.ToInt64():X} childWorker=0x{childWorker.ToInt64():X} topWorker=0x{topWorker.ToInt64():X} setting={settings.AttachMode}");

        switch (settings.AttachMode)
        {
            case "workerw" when topWorker != IntPtr.Zero: return (topWorker, "workerw");
            case "workerw" when childWorker != IntPtr.Zero: return (childWorker, "child-workerw");
            case "progman": return (progman, "progman");
        }
        if (childWorker != IntPtr.Zero && defViewInProgman != IntPtr.Zero) return (progman, "progman");
        if (topWorker != IntPtr.Zero) return (topWorker, "workerw");
        if (childWorker != IntPtr.Zero) return (childWorker, "child-workerw");
        return (progman, "progman");
    }

    static void Attach(DesktopWindow win, IntPtr parent, string mode)
    {
        var hwnd = new WindowInteropHelper(win).EnsureHandle();
        var ex = Native.GetWindowLongPtr(hwnd, Native.GWL_EXSTYLE).ToInt64();
        Native.SetWindowLongPtr(hwnd, Native.GWL_EXSTYLE, new IntPtr(ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE));
        Native.SetParent(hwnd, parent);
        win.Show();

        var origin = new Native.POINT { X = win.Bounds.Left, Y = win.Bounds.Top };
        Native.ScreenToClient(parent, ref origin);
        var insertAfter = IntPtr.Zero;
        var flags = Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW;
        if (mode == "progman")
        {
            var defView = Native.FindWindowEx(parent, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (defView != IntPtr.Zero) insertAfter = defView;
            else flags |= Native.SWP_NOZORDER;
        }
        else flags |= Native.SWP_NOZORDER;
        Native.SetWindowPos(hwnd, insertAfter, origin.X, origin.Y, win.Bounds.Width, win.Bounds.Height, flags);
    }

    public void UpdatePlayback()
    {
        if (windows.Count == 0) { PauseReason = ""; StateChanged?.Invoke(); return; }
        string reason = "";
        if (settings.UserPaused) reason = "Paused";
        else if (sessionLocked) reason = "Paused while locked";
        else if (settings.PauseOnBattery && WF.SystemInformation.PowerStatus.PowerLineStatus == WF.PowerLineStatus.Offline) reason = "Paused on battery";

        var covered = reason == "" && settings.PauseWhenCovered ? CoveredScreens() : new HashSet<System.Drawing.Rectangle>();
        foreach (var w in windows)
        {
            bool play = reason == "" && !covered.Contains(w.Bounds);
            if (playingState[w] != play)
            {
                playingState[w] = play;
                w.View.SetPlaying(play);
            }
        }
        if (reason == "" && covered.Count >= windows.Count) reason = "Paused while covered";
        PauseReason = reason;
        StateChanged?.Invoke();
    }

    HashSet<System.Drawing.Rectangle> CoveredScreens()
    {
        var covered = new HashSet<System.Drawing.Rectangle>();
        var screens = WF.Screen.AllScreens;
        uint ownPid = (uint)Environment.ProcessId;
        Native.EnumWindows((h, _) =>
        {
            if (!Native.IsWindowVisible(h) || Native.IsIconic(h) || Native.IsCloaked(h)) return true;
            Native.GetWindowThreadProcessId(h, out uint pid);
            if (pid == ownPid) return true;
            if (ignoredClasses.Contains(Native.ClassName(h))) return true;
            if (!Native.GetWindowRect(h, out var r) || r.Right - r.Left < 100 || r.Bottom - r.Top < 100) return true;
            bool zoomed = Native.IsZoomed(h);
            foreach (var s in screens)
            {
                var b = s.Bounds;
                var wa = s.WorkingArea;
                bool fullscreen = r.Left <= b.Left && r.Top <= b.Top && r.Right >= b.Right && r.Bottom >= b.Bottom;
                bool maximizedHere = zoomed && r.Left <= wa.Left + 16 && r.Top <= wa.Top + 16 && r.Right >= wa.Right - 16 && r.Bottom >= wa.Bottom - 16;
                if (fullscreen || maximizedHere) covered.Add(b);
            }
            return true;
        }, IntPtr.Zero);
        return covered;
    }
}
