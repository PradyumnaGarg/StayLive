using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Windows.Media.Editing;
using Windows.Storage;
using Windows.System.UserProfile;

namespace StayLive;

static class SystemIntegration
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string DesktopKey = @"Control Panel\Desktop";
    static string ExePath => Environment.ProcessPath ?? "";

    public static bool StartsWithWindows
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue("StayLive") is string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue("StayLive", $"\"{ExePath}\" --background");
            else key.DeleteValue("StayLive", false);
        }
    }

    public static bool IsScreenSaverInstalled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(DesktopKey);
        var current = key?.GetValue("SCRNSAVE.EXE") as string;
        if (string.IsNullOrEmpty(current)) return false;
        return string.Equals(Path.GetFullPath(current), Path.GetFullPath(Native.ShortPath(AppPaths.ScreenSaverFile)), StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetFullPath(current), Path.GetFullPath(AppPaths.ScreenSaverFile), StringComparison.OrdinalIgnoreCase);
    }

    public static void RefreshScreenSaverCopy()
    {
        try
        {
            if (!File.Exists(AppPaths.ScreenSaverFile) || string.IsNullOrEmpty(ExePath)) return;
            var exe = new FileInfo(ExePath);
            var scr = new FileInfo(AppPaths.ScreenSaverFile);
            if (exe.Length != scr.Length || exe.LastWriteTimeUtc > scr.LastWriteTimeUtc) File.Copy(ExePath, AppPaths.ScreenSaverFile, true);
        }
        catch (Exception e) { Log.Write($"screen saver refresh failed: {e.Message}"); }
    }

    public static void InstallScreenSaver()
    {
        Directory.CreateDirectory(AppPaths.Root);
        File.Copy(ExePath, AppPaths.ScreenSaverFile, true);
        using (var key = Registry.CurrentUser.CreateSubKey(DesktopKey))
        {
            key.SetValue("SCRNSAVE.EXE", Native.ShortPath(AppPaths.ScreenSaverFile));
            key.SetValue("ScreenSaveActive", "1");
            if (key.GetValue("ScreenSaveTimeOut") is not string timeout || timeout == "0") key.SetValue("ScreenSaveTimeOut", "600");
        }
        Native.SystemParametersInfo(Native.SPI_SETSCREENSAVEACTIVE, 1, IntPtr.Zero, Native.SPIF_UPDATEINIFILE | Native.SPIF_SENDCHANGE);
        Log.Write("screen saver installed");
    }

    public static void RemoveScreenSaver()
    {
        if (IsScreenSaverInstalled())
        {
            using var key = Registry.CurrentUser.CreateSubKey(DesktopKey);
            key.DeleteValue("SCRNSAVE.EXE", false);
            key.SetValue("ScreenSaveActive", "0");
            Native.SystemParametersInfo(Native.SPI_SETSCREENSAVEACTIVE, 0, IntPtr.Zero, Native.SPIF_UPDATEINIFILE | Native.SPIF_SENDCHANGE);
        }
        try { File.Delete(AppPaths.ScreenSaverFile); } catch { }
    }

    public static void OpenScreenSaverSettings() => Shell("control.exe", "desk.cpl,,@screensaver");

    public static void OpenLockScreenSettings() => Shell("ms-settings:lockscreen");

    public static void OpenFolder(string path) => Shell("explorer.exe", $"\"{path}\"");

    public static void OpenUrl(string url) => Shell(url);

    static void Shell(string file, string args = "")
    {
        try { Process.Start(new ProcessStartInfo(file, args) { UseShellExecute = true }); }
        catch (Exception e) { Log.Write($"open {file} failed: {e.Message}"); }
    }

    public static void Uninstall()
    {
        try { StartsWithWindows = false; } catch { }
        try { RemoveScreenSaver(); } catch { }
        Log.Write("uninstall cleanup done");
    }

    public static async Task<(bool applied, string picture)> SetLockScreenAsync(Wallpaper w, Library library)
    {
        Directory.CreateDirectory(AppPaths.Pictures);
        var safe = string.Join("_", w.Name.Split(Path.GetInvalidFileNameChars()));
        var picture = Path.Combine(AppPaths.Pictures, $"{safe}.jpg");

        if (w.BuiltInKey is { } key)
        {
            var still = BuiltInScene.RenderStill(key, 3840, 2160);
            var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
            encoder.Frames.Add(BitmapFrame.Create(still));
            using var fs = File.Create(picture);
            encoder.Save(fs);
        }
        else
        {
            var file = await StorageFile.GetFileFromPathAsync(library.VideoPath(w));
            var clip = await MediaClip.CreateFromFileAsync(file);
            var composition = new MediaComposition();
            composition.Clips.Add(clip);
            var at = TimeSpan.FromSeconds(Math.Min(1.0, Math.Max(0, w.Duration / 2)));
            int width = w.Width > 0 ? w.Width : 1920, height = w.Height > 0 ? w.Height : 1080;
            using var frame = await composition.GetThumbnailAsync(at, width, height, VideoFramePrecision.NearestFrame);
            using var input = frame.AsStreamForRead();
            using var output = File.Create(picture);
            await input.CopyToAsync(output);
        }

        try
        {
            var image = await StorageFile.GetFileFromPathAsync(picture);
            await LockScreen.SetImageFileAsync(image);
            Log.Write($"lock screen set to {picture}");
            return (true, picture);
        }
        catch (Exception e)
        {
            Log.Write($"lock screen API failed: {e.Message}");
            return (false, picture);
        }
    }
}
