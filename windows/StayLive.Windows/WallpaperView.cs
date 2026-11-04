using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace StayLive;

sealed class WallpaperView : Grid
{
    readonly MediaElement? media;
    readonly BuiltInScene? scene;
    bool playing;

    public WallpaperView(Wallpaper wallpaper, string? videoPath, bool audio, double volume)
    {
        Background = Brushes.Black;
        ClipToBounds = true;
        if (wallpaper.BuiltInKey is { } key)
        {
            scene = new BuiltInScene(key, animate: false);
            Children.Add(scene);
        }
        else if (videoPath != null)
        {
            media = new MediaElement
            {
                LoadedBehavior = MediaState.Manual,
                UnloadedBehavior = MediaState.Close,
                Stretch = Stretch.UniformToFill,
                ScrubbingEnabled = false,
                IsMuted = !audio,
                Volume = volume,
                Source = new Uri(videoPath),
            };
            media.MediaEnded += (_, _) =>
            {
                media.Position = TimeSpan.Zero;
                if (playing) media.Play();
            };
            media.MediaFailed += (_, e) => Log.Write($"playback failed for {videoPath}: {e.ErrorException?.Message}");
            Children.Add(media);
        }
    }

    public void SetPlaying(bool play)
    {
        if (play == playing) return;
        playing = play;
        scene?.SetPlaying(play);
        if (media != null)
        {
            if (play) media.Play();
            else media.Pause();
        }
    }

    public void SetAudio(bool on, double volume)
    {
        if (media == null) return;
        media.IsMuted = !on;
        media.Volume = volume;
    }

    public void Close()
    {
        scene?.SetPlaying(false);
        if (media != null)
        {
            media.Stop();
            media.Close();
        }
    }
}
