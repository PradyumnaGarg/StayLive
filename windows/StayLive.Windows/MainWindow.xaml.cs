using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace StayLive;

public partial class MainWindow : Window
{
    readonly App app;
    Guid? selectedId;
    bool showSettings;
    WallpaperView? preview;

    Settings Settings => app.Settings;
    Library Library => app.Library;
    DesktopHost Desktop => app.Desktop;

    internal MainWindow(App app)
    {
        this.app = app;
        InitializeComponent();
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/StayLive.png"));
        selectedId = Settings.DesktopId ?? Library.BuiltIns[0].Id;
        Drop += OnDrop;
        DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        };
        RenderLibrary();
        RenderSide();
        RefreshStatus();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        e.Cancel = true;
        ClosePreview();
        Hide();
        app.MainHidden();
    }

    internal void RefreshStatus()
    {
        var current = Desktop.Current;
        if (current == null) StatusText.Text = "No wallpaper on the desktop";
        else if (Desktop.DisplayCount == 0) StatusText.Text = "Couldn't reach the desktop layer";
        else if (Desktop.PauseReason != "") StatusText.Text = $"{Desktop.PauseReason} · {current.Name}";
        else StatusText.Text = $"Playing {current.Name} on {Desktop.DisplayCount} display{(Desktop.DisplayCount == 1 ? "" : "s")}";
        PauseButton.Content = Settings.UserPaused ? "Resume" : "Pause";
        PauseButton.IsEnabled = current != null;
    }

    void RenderLibrary()
    {
        BuiltInPanel.Children.Clear();
        foreach (var w in Library.BuiltIns) BuiltInPanel.Children.Add(Card(w));
        VideoPanel.Children.Clear();
        foreach (var w in Library.Videos) VideoPanel.Children.Add(Card(w));
    }

    UIElement Card(Wallpaper w)
    {
        bool selected = w.Id == selectedId && !showSettings;
        bool onDesktop = w.Id == Settings.DesktopId;

        FrameworkElement thumb;
        if (w.BuiltInKey is { } key) thumb = new BuiltInScene(key, animate: false);
        else
        {
            var path = Library.ThumbnailPath(w);
            if (File.Exists(path))
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(path);
                bmp.EndInit();
                thumb = new Image { Source = bmp, Stretch = Stretch.UniformToFill };
            }
            else thumb = new Border { Background = (Brush)FindResource("Ink3") };
        }

        var media = new Grid { Height = 124, ClipToBounds = true };
        media.Children.Add(thumb);
        if (onDesktop)
        {
            media.Children.Add(new Border
            {
                Background = (Brush)FindResource("Accent"),
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(9, 3, 9, 3),
                Margin = new Thickness(10),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = "On desktop", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Ink") },
            });
        }

        var text = new StackPanel { Margin = new Thickness(14, 10, 14, 12) };
        text.Children.Add(new TextBlock { Text = w.Name, FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap });
        text.Children.Add(new TextBlock { Text = w.Meta, FontSize = 12.5, Foreground = (Brush)FindResource("Dim"), Margin = new Thickness(0, 2, 0, 0) });

        var stack = new StackPanel();
        stack.Children.Add(media);
        stack.Children.Add(text);

        var card = new Border
        {
            Width = 220,
            Margin = new Thickness(0, 0, 14, 14),
            CornerRadius = new CornerRadius(14),
            Background = (Brush)FindResource("Ink2"),
            BorderBrush = (Brush)FindResource(selected ? "Accent" : "Line"),
            BorderThickness = new Thickness(selected ? 2 : 1),
            Cursor = Cursors.Hand,
            Child = stack,
        };
        card.Loaded += (_, _) => card.Clip = new RectangleGeometry(new Rect(0, 0, card.ActualWidth, card.ActualHeight), 14, 14);
        card.MouseLeftButtonUp += (_, _) =>
        {
            selectedId = w.Id;
            showSettings = false;
            RenderLibrary();
            RenderSide();
        };
        card.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) ApplyDesktop(w); };
        return card;
    }

    void ClosePreview()
    {
        preview?.Close();
        preview = null;
    }

    void RenderSide()
    {
        ClosePreview();
        SidePanel.Children.Clear();
        SettingsButton.Content = showSettings ? "Library" : "Settings";
        if (showSettings) { RenderSettings(); return; }

        var w = Library.Item(selectedId);
        if (w == null)
        {
            SidePanel.Children.Add(Heading("Pick a wallpaper"));
            SidePanel.Children.Add(Body("Choose one of the built-in wallpapers or drop in your own video."));
            return;
        }

        preview = new WallpaperView(w, w.IsBuiltIn ? null : Library.VideoPath(w), audio: false, volume: 0);
        var frame = new Border { CornerRadius = new CornerRadius(14), Height = 186, ClipToBounds = true, Child = preview, Margin = new Thickness(0, 0, 0, 18) };
        frame.Loaded += (_, _) =>
        {
            frame.Clip = new RectangleGeometry(new Rect(0, 0, frame.ActualWidth, frame.ActualHeight), 14, 14);
            preview?.SetPlaying(true);
        };
        SidePanel.Children.Add(frame);
        SidePanel.Children.Add(Heading(w.Name));
        SidePanel.Children.Add(Body(w.Meta));

        bool onDesktop = w.Id == Settings.DesktopId;
        SidePanel.Children.Add(Label("DESKTOP"));
        if (onDesktop)
        {
            SidePanel.Children.Add(Button("Stop desktop wallpaper", ghost: true, () => { Desktop.Apply(null); Refresh(); }));
        }
        else
        {
            SidePanel.Children.Add(Button("Set as desktop wallpaper", ghost: false, () => ApplyDesktop(w)));
        }

        SidePanel.Children.Add(Label("SCREEN SAVER"));
        bool isSaver = SystemIntegration.IsScreenSaverInstalled() && (Settings.ScreenSaverId ?? Settings.DesktopId) == w.Id;
        SidePanel.Children.Add(isSaver
            ? Body("This is your screen saver. Windows starts it after the wait time you pick in screen saver settings.")
            : Button("Use as screen saver", ghost: true, () => UseAsScreenSaver(w)));

        SidePanel.Children.Add(Label("LOCK SCREEN"));
        SidePanel.Children.Add(Button("Use a still as lock screen", ghost: true, () => _ = UseForLockScreen(w)));
        SidePanel.Children.Add(Body("Windows only allows a still picture on the lock screen, so StayLive uses a frame from this wallpaper."));

        if (!w.IsBuiltIn)
        {
            SidePanel.Children.Add(Label("MANAGE"));
            SidePanel.Children.Add(Button("Remove from library", ghost: true, () => Remove(w)));
        }
    }

    void RenderSettings()
    {
        SidePanel.Children.Add(Heading("Settings"));

        SidePanel.Children.Add(Label("DESKTOP"));
        SidePanel.Children.Add(Toggle("Play sound on the main display", Settings.SoundEnabled, v => { Settings.SoundEnabled = v; Settings.Save(); Desktop.ApplyAudio(); }));
        SidePanel.Children.Add(VolumeSlider(Settings.Volume, v => { Settings.Volume = v; Settings.Save(); Desktop.ApplyAudio(); }));
        SidePanel.Children.Add(Toggle("Pause on battery", Settings.PauseOnBattery, v => { Settings.PauseOnBattery = v; Settings.Save(); Desktop.UpdatePlayback(); }));
        SidePanel.Children.Add(Toggle("Pause when a full-screen or maximized window covers the desktop", Settings.PauseWhenCovered, v => { Settings.PauseWhenCovered = v; Settings.Save(); Desktop.UpdatePlayback(); }));

        SidePanel.Children.Add(Label("SCREEN SAVER"));
        SidePanel.Children.Add(Toggle("Play sound", Settings.SaverSound, v => { Settings.SaverSound = v; Settings.Save(); }));
        SidePanel.Children.Add(VolumeSlider(Settings.SaverVolume, v => { Settings.SaverVolume = v; Settings.Save(); }));
        SidePanel.Children.Add(Button("Windows screen saver settings", ghost: true, SystemIntegration.OpenScreenSaverSettings));
        if (SystemIntegration.IsScreenSaverInstalled())
            SidePanel.Children.Add(Button("Stop using StayLive as screen saver", ghost: true, () => { SystemIntegration.RemoveScreenSaver(); RenderSide(); }));

        SidePanel.Children.Add(Label("GENERAL"));
        bool starts = false;
        try { starts = SystemIntegration.StartsWithWindows; } catch { }
        SidePanel.Children.Add(Toggle("Start with Windows", starts, v =>
        {
            try { SystemIntegration.StartsWithWindows = v; } catch (Exception e) { Log.Write($"startup toggle failed: {e.Message}"); }
        }));

        SidePanel.Children.Add(Label("TROUBLESHOOTING"));
        SidePanel.Children.Add(Body("If the wallpaper doesn't show behind your icons, try another desktop layer."));
        var modes = new ComboBox { Margin = new Thickness(0, 4, 0, 8), FontSize = 14 };
        foreach (var (key, name) in new[] { ("auto", "Automatic"), ("workerw", "WorkerW (Windows 10, older 11)"), ("progman", "Progman (Windows 11 24H2+)") })
        {
            modes.Items.Add(new ComboBoxItem { Content = name, Tag = key, IsSelected = Settings.AttachMode == key });
        }
        modes.SelectionChanged += (_, _) =>
        {
            if (modes.SelectedItem is ComboBoxItem { Tag: string key })
            {
                Settings.AttachMode = key;
                Settings.Save();
                Desktop.Rebuild();
            }
        };
        SidePanel.Children.Add(modes);
        SidePanel.Children.Add(Button("Open log folder", ghost: true, () => SystemIntegration.OpenFolder(AppPaths.Root)));

        SidePanel.Children.Add(Label("ABOUT"));
        var version = typeof(App).Assembly.GetName().Version;
        SidePanel.Children.Add(Body($"StayLive for Windows {version?.ToString(3)} · free and open source under the MIT license."));
        SidePanel.Children.Add(Button("View on GitHub", ghost: true, () => SystemIntegration.OpenUrl("https://github.com/PradyumnaGarg/StayLive")));
        SidePanel.Children.Add(Button("Quit StayLive", ghost: true, app.Quit));
    }

    void ApplyDesktop(Wallpaper w)
    {
        Desktop.Apply(w);
        Refresh();
    }

    void UseAsScreenSaver(Wallpaper w)
    {
        try
        {
            Settings.ScreenSaverId = w.Id;
            Settings.Save();
            SystemIntegration.InstallScreenSaver();
            RenderSide();
        }
        catch (Exception e)
        {
            Log.Write($"screen saver install failed: {e}");
            MessageBox.Show(this, $"Couldn't set the screen saver.\n\n{e.Message}", "StayLive");
        }
    }

    async Task UseForLockScreen(Wallpaper w)
    {
        try
        {
            var (applied, picture) = await SystemIntegration.SetLockScreenAsync(w, Library);
            if (applied)
            {
                MessageBox.Show(this, "Your lock screen now shows a still from this wallpaper.", "StayLive");
            }
            else
            {
                MessageBox.Show(this, $"Windows didn't let StayLive change the lock screen directly. The picture is saved here:\n\n{picture}\n\nChoose it under Lock screen → Personalize your lock screen → Picture.", "StayLive");
                SystemIntegration.OpenLockScreenSettings();
            }
        }
        catch (Exception e)
        {
            Log.Write($"lock screen failed: {e}");
            MessageBox.Show(this, $"Couldn't make a lock screen picture from this video.\n\n{e.Message}", "StayLive");
        }
    }

    void Remove(Wallpaper w)
    {
        if (MessageBox.Show(this, $"Remove “{w.Name}” from StayLive? The original file you imported isn't touched.", "StayLive", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        ClosePreview();
        if (Settings.DesktopId == w.Id) Desktop.Apply(null);
        if (Settings.ScreenSaverId == w.Id) { Settings.ScreenSaverId = null; Settings.Save(); }
        Library.Remove(w);
        selectedId = Settings.DesktopId ?? Library.BuiltIns[0].Id;
        Refresh();
    }

    void Refresh()
    {
        RenderLibrary();
        RenderSide();
        RefreshStatus();
    }

    void PauseButton_Click(object sender, RoutedEventArgs e) => Desktop.SetUserPaused(!Settings.UserPaused);

    void SettingsButton_Click(object sender, RoutedEventArgs e)
    {
        showSettings = !showSettings;
        RenderLibrary();
        RenderSide();
    }

    async void AddButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Multiselect = true,
            Title = "Add videos to StayLive",
            Filter = "Videos|" + string.Join(";", Library.Extensions.Select(x => "*" + x)),
        };
        if (dialog.ShowDialog(this) == true) await Import(dialog.FileNames);
    }

    async void OnDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) await Import(files);
    }

    async Task Import(string[] files)
    {
        var videos = files.Where(Library.IsVideo).ToArray();
        if (videos.Length == 0)
        {
            MessageBox.Show(this, "Those files aren't videos StayLive can play.", "StayLive");
            return;
        }
        AddButton.IsEnabled = false;
        ImportText.Visibility = Visibility.Visible;
        Wallpaper? last = null;
        int failed = 0;
        for (int i = 0; i < videos.Length; i++)
        {
            ImportText.Text = $"Importing {i + 1} of {videos.Length}: {Path.GetFileName(videos[i])}";
            var w = await Library.ImportAsync(videos[i]);
            if (w == null) failed++;
            else last = w;
        }
        ImportText.Visibility = Visibility.Collapsed;
        AddButton.IsEnabled = true;
        if (last != null) selectedId = last.Id;
        showSettings = false;
        Refresh();
        if (failed > 0) MessageBox.Show(this, $"{failed} video{(failed == 1 ? "" : "s")} couldn't be imported. Details are in the log.", "StayLive");
    }

    TextBlock Heading(string text) => new() { Text = text, FontFamily = (FontFamily)FindResource("Display"), FontSize = 24, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };

    TextBlock Body(string text) => new() { Text = text, FontSize = 13.5, Foreground = (Brush)FindResource("Dim"), Margin = new Thickness(0, 0, 0, 8), LineHeight = 20 };

    TextBlock Label(string text) => new() { Text = text, Style = (Style)FindResource("SectionLabel") };

    Button Button(string text, bool ghost, Action onClick)
    {
        var b = new Button { Content = text, Style = (Style)FindResource(ghost ? "GhostButton" : "PillButton"), HorizontalAlignment = HorizontalAlignment.Stretch };
        b.Click += (_, _) => onClick();
        return b;
    }

    CheckBox Toggle(string text, bool value, Action<bool> onChange)
    {
        var c = new CheckBox { IsChecked = value, Content = new TextBlock { Text = text, FontSize = 14 } };
        c.Checked += (_, _) => onChange(true);
        c.Unchecked += (_, _) => onChange(false);
        return c;
    }

    UIElement VolumeSlider(double value, Action<double> onChange)
    {
        var panel = new DockPanel { Margin = new Thickness(26, 0, 0, 8) };
        var label = new TextBlock { Text = "Volume", FontSize = 13, Foreground = (Brush)FindResource("Dim"), Width = 60, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(label, Dock.Left);
        var slider = new Slider { Minimum = 0, Maximum = 1, Value = value, VerticalAlignment = VerticalAlignment.Center };
        slider.ValueChanged += (_, e) => onChange(e.NewValue);
        panel.Children.Add(label);
        panel.Children.Add(slider);
        return panel;
    }
}
