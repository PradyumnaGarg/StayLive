using System;
using System.IO;
using System.Text.Json;

namespace StayLive;

static class AppPaths
{
    public static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "StayLive");
    public static readonly string Videos = Path.Combine(Root, "Videos");
    public static readonly string Thumbnails = Path.Combine(Root, "Thumbnails");
    public static readonly string LibraryFile = Path.Combine(Root, "library.json");
    public static readonly string SettingsFile = Path.Combine(Root, "settings.json");
    public static readonly string LogFile = Path.Combine(Root, "log.txt");
    public static readonly string ScreenSaverFile = Path.Combine(Root, "StayLive.scr");
    public static readonly string Pictures = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "StayLive");

    public static void Ensure()
    {
        Directory.CreateDirectory(Videos);
        Directory.CreateDirectory(Thumbnails);
    }
}

static class Log
{
    static readonly object Gate = new();

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(AppPaths.Root);
                var info = new FileInfo(AppPaths.LogFile);
                if (info.Exists && info.Length > 1_000_000) info.Delete();
                File.AppendAllText(AppPaths.LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}{Environment.NewLine}");
            }
        }
        catch { }
    }
}

sealed class Settings
{
    public Guid? DesktopId { get; set; }
    public Guid? ScreenSaverId { get; set; }
    public bool UserPaused { get; set; }
    public bool PauseOnBattery { get; set; } = true;
    public bool PauseWhenCovered { get; set; } = true;
    public bool SoundEnabled { get; set; }
    public double Volume { get; set; } = 0.6;
    public bool SaverSound { get; set; }
    public double SaverVolume { get; set; } = 0.6;
    public bool DidConfigureStartup { get; set; }
    public bool DidShowTrayHint { get; set; }
    public string AttachMode { get; set; } = "auto";

    static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(AppPaths.SettingsFile)) ?? new Settings();
        }
        catch (Exception e) { Log.Write($"settings load failed: {e.Message}"); }
        return new Settings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.Root);
            File.WriteAllText(AppPaths.SettingsFile, JsonSerializer.Serialize(this, Options));
        }
        catch (Exception e) { Log.Write($"settings save failed: {e.Message}"); }
    }
}
