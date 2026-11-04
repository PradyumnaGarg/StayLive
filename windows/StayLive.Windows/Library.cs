using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Windows.Storage;
using Windows.Storage.FileProperties;

namespace StayLive;

sealed class Wallpaper
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string FileName { get; set; } = "";
    public double Duration { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public DateTime AddedAt { get; set; }
    public string? BuiltInKey { get; set; }

    public bool IsBuiltIn => BuiltInKey != null;

    public string ResolutionLabel => Height switch
    {
        >= 2160 => "4K",
        >= 1440 => "1440p",
        >= 1080 => "1080p",
        >= 720 => "720p",
        > 0 => $"{Width}×{Height}",
        _ => "Video",
    };

    public string DurationLabel
    {
        get
        {
            var s = (int)Math.Round(Duration);
            return $"{s / 60}:{s % 60:00}";
        }
    }

    public string Meta => IsBuiltIn ? "Built-in · drawn live" : $"{ResolutionLabel} · {DurationLabel}";
}

sealed class Library
{
    public static readonly string[] Extensions = { ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm" };

    public List<Wallpaper> BuiltIns { get; } = BuiltInStyle.All.Select(s => new Wallpaper
    {
        Id = s.Id,
        Name = s.Name,
        BuiltInKey = s.Key,
        Width = 1920,
        Height = 1080,
    }).ToList();

    public List<Wallpaper> Videos { get; private set; } = new();

    public IEnumerable<Wallpaper> All => BuiltIns.Concat(Videos);

    public Wallpaper? Item(Guid? id) => id == null ? null : All.FirstOrDefault(w => w.Id == id);

    public string VideoPath(Wallpaper w) => Path.Combine(AppPaths.Videos, w.FileName);

    public string ThumbnailPath(Wallpaper w) => Path.Combine(AppPaths.Thumbnails, $"{w.Id}.thumb");

    public void Load()
    {
        try
        {
            if (File.Exists(AppPaths.LibraryFile))
            {
                var items = JsonSerializer.Deserialize<List<Wallpaper>>(File.ReadAllText(AppPaths.LibraryFile)) ?? new();
                Videos = items.Where(w => File.Exists(VideoPath(w))).OrderByDescending(w => w.AddedAt).ToList();
            }
        }
        catch (Exception e) { Log.Write($"library load failed: {e.Message}"); }
    }

    void Save()
    {
        try { File.WriteAllText(AppPaths.LibraryFile, JsonSerializer.Serialize(Videos, new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception e) { Log.Write($"library save failed: {e.Message}"); }
    }

    public static bool IsVideo(string path) => Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    public async Task<Wallpaper?> ImportAsync(string source)
    {
        var id = Guid.NewGuid();
        var dest = Path.Combine(AppPaths.Videos, id + Path.GetExtension(source).ToLowerInvariant());
        try
        {
            await Task.Run(() => File.Copy(source, dest));
            var w = new Wallpaper
            {
                Id = id,
                Name = Path.GetFileNameWithoutExtension(source),
                FileName = Path.GetFileName(dest),
                AddedAt = DateTime.Now,
            };
            var file = await StorageFile.GetFileFromPathAsync(dest);
            try
            {
                var props = await file.Properties.GetVideoPropertiesAsync();
                w.Duration = props.Duration.TotalSeconds;
                w.Width = (int)props.Width;
                w.Height = (int)props.Height;
            }
            catch (Exception e) { Log.Write($"video properties failed for {source}: {e.Message}"); }
            await SaveThumbnailAsync(file, ThumbnailPath(w));
            Videos.Insert(0, w);
            Save();
            Log.Write($"imported {source} as {w.FileName} ({w.Width}x{w.Height}, {w.Duration:0.0}s)");
            return w;
        }
        catch (Exception e)
        {
            Log.Write($"import failed for {source}: {e}");
            try { File.Delete(dest); } catch { }
            return null;
        }
    }

    static async Task SaveThumbnailAsync(StorageFile file, string path)
    {
        try
        {
            using var thumb = await file.GetThumbnailAsync(ThumbnailMode.VideosView, 640, ThumbnailOptions.ResizeThumbnail);
            if (thumb == null || thumb.Size == 0) return;
            using var input = thumb.AsStreamForRead();
            using var output = File.Create(path);
            await input.CopyToAsync(output);
        }
        catch (Exception e) { Log.Write($"thumbnail failed: {e.Message}"); }
    }

    public void Remove(Wallpaper w)
    {
        Videos.Remove(w);
        Save();
        try { File.Delete(VideoPath(w)); } catch (Exception e) { Log.Write($"delete video failed: {e.Message}"); }
        try { File.Delete(ThumbnailPath(w)); } catch { }
    }

    public void Rename(Wallpaper w, string name)
    {
        w.Name = name;
        Save();
    }
}
