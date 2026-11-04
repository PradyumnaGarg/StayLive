using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using WF = System.Windows.Forms;

namespace StayLive;

sealed class ScreenSaverWindow : Window
{
    readonly WallpaperView view;
    Point? firstMouse;

    public ScreenSaverWindow(WallpaperView view, WF.Screen screen)
    {
        this.view = view;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Cursor = Cursors.None;
        Background = System.Windows.Media.Brushes.Black;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Content = view;
        var b = screen.Bounds;
        void Place() => Native.SetWindowPos(new WindowInteropHelper(this).Handle, Native.HWND_TOPMOST, b.Left, b.Top, b.Width, b.Height, Native.SWP_SHOWWINDOW);
        SourceInitialized += (_, _) => Place();
        Loaded += (_, _) => { Place(); view.SetPlaying(true); };
        KeyDown += (_, _) => Exit();
        MouseDown += (_, _) => Exit();
        MouseMove += (_, e) =>
        {
            var p = e.GetPosition(this);
            if (firstMouse is not { } first) { firstMouse = p; return; }
            if (Math.Abs(p.X - first.X) > 12 || Math.Abs(p.Y - first.Y) > 12) Exit();
        };
    }

    static void Exit()
    {
        Application.Current.Shutdown();
    }

    protected override void OnClosed(EventArgs e)
    {
        view.Close();
        base.OnClosed(e);
    }
}

static class ScreenSaverMode
{
    public static void Run(Settings settings, Library library)
    {
        library.Load();
        var wallpaper = library.Item(settings.ScreenSaverId) ?? library.Item(settings.DesktopId) ?? library.BuiltIns[0];
        Log.Write($"screen saver: {wallpaper.Name}");
        var windows = new List<ScreenSaverWindow>();
        foreach (var screen in WF.Screen.AllScreens)
        {
            var view = new WallpaperView(wallpaper, wallpaper.IsBuiltIn ? null : library.VideoPath(wallpaper),
                settings.SaverSound && screen.Primary, settings.SaverVolume);
            var win = new ScreenSaverWindow(view, screen);
            windows.Add(win);
            win.Show();
        }
        windows[0].Activate();
    }
}
