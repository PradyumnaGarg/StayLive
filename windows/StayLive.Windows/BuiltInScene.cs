using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace StayLive;

sealed record BuiltInStyle(string Key, string Name, Guid Id)
{
    public static readonly BuiltInStyle[] All =
    {
        new("aurora", "Aurora", new Guid("5a1e0001-0000-4000-8000-000000000001")),
        new("colorFlow", "Color Flow", new Guid("5a1e0001-0000-4000-8000-000000000002")),
        new("starfield", "Starfield", new Guid("5a1e0001-0000-4000-8000-000000000003")),
        new("duskWaves", "Dusk Waves", new Guid("5a1e0001-0000-4000-8000-000000000004")),
    };
}

sealed class BuiltInScene : FrameworkElement
{
    const double LoopSeconds = 20;
    readonly string key;
    readonly DispatcherTimer timer;
    readonly Stopwatch clock = new();
    double offset;

    public BuiltInScene(string key, bool animate, double phase = 0.8)
    {
        this.key = key;
        offset = phase;
        timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(1000.0 / 30) };
        timer.Tick += (_, _) => InvalidateVisual();
        if (animate)
        {
            Loaded += (_, _) => SetPlaying(true);
            Unloaded += (_, _) => SetPlaying(false);
        }
    }

    double Phase => offset + clock.Elapsed.TotalSeconds / LoopSeconds * 2 * Math.PI;

    public void SetPlaying(bool playing)
    {
        if (playing && !timer.IsEnabled) { clock.Start(); timer.Start(); }
        else if (!playing && timer.IsEnabled) { clock.Stop(); timer.Stop(); }
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));
        Draw(dc, key, w, h, Phase);
        dc.Pop();
    }

    public static BitmapSource RenderStill(string key, int width, int height, double phase = 0.8)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) Draw(dc, key, width, height, phase);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    struct SeededRandom
    {
        ulong state;
        public SeededRandom(ulong seed) { state = seed; }
        public double Next()
        {
            unchecked { state = state * 6364136223846793005UL + 1442695040888963407UL; }
            return (state >> 11) / (double)(1UL << 53);
        }
    }

    static readonly Dictionary<uint, Brush> BrushCache = new();

    static Brush Solid(double r, double g, double b, double a = 1)
    {
        var c = Color.FromArgb((byte)(Math.Clamp(a, 0, 1) * 255), (byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
        uint k = (uint)(c.A << 24 | c.R << 16 | c.G << 8 | c.B);
        if (!BrushCache.TryGetValue(k, out var brush))
        {
            brush = new SolidColorBrush(c);
            brush.Freeze();
            BrushCache[k] = brush;
        }
        return brush;
    }

    static Color C(double r, double g, double b, double a = 1) =>
        Color.FromArgb((byte)(a * 255), (byte)(r * 255), (byte)(g * 255), (byte)(b * 255));

    static Brush Vertical(params (double offset, Color color)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        foreach (var (o, c) in stops) brush.GradientStops.Add(new GradientStop(c, o));
        brush.Freeze();
        return brush;
    }

    static readonly Dictionary<Color, Brush> GlowCache = new();

    static void Glow(DrawingContext dc, double x, double y, double radius, Color c)
    {
        if (!GlowCache.TryGetValue(c, out var brush))
        {
            var rg = new RadialGradientBrush(c, Color.FromArgb(0, c.R, c.G, c.B));
            rg.Freeze();
            GlowCache[c] = brush = rg;
        }
        dc.DrawEllipse(brush, null, new Point(x, y), radius, radius);
    }

    static void Polygon(DrawingContext dc, Brush brush, IList<Point> points)
    {
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(points[0], true, true);
            ctx.PolyLineTo(points.Skip(1).ToList(), false, false);
        }
        geometry.Freeze();
        dc.DrawGeometry(brush, null, geometry);
    }

    static readonly Brush AuroraSky = Vertical((0, C(0.01, 0.02, 0.07)), (1, C(0.02, 0.06, 0.12)));
    static readonly Brush FlowSky = Vertical((0, C(0.05, 0.03, 0.10)), (1, C(0.02, 0.02, 0.05)));
    static readonly Brush StarSky = Vertical((0, C(0.02, 0.02, 0.06)), (1, C(0.03, 0.01, 0.08)));
    static readonly Brush DuskSky = Vertical((0, C(0.10, 0.08, 0.25)), (0.4, C(0.55, 0.25, 0.55)), (0.65, C(0.98, 0.55, 0.35)), (1, C(0.98, 0.55, 0.35)));

    static void Draw(DrawingContext dc, string key, double w, double h, double t)
    {
        var full = new Rect(0, 0, w, h);
        double s = h / 1080;
        switch (key)
        {
            case "aurora":
            {
                dc.DrawRectangle(AuroraSky, null, full);
                var rng = new SeededRandom(7);
                for (int i = 0; i < 220; i++)
                {
                    double x = rng.Next() * w, y = h - (h * 0.35 + rng.Next() * h * 0.65), size = (0.6 + rng.Next() * 1.6) * s;
                    dc.DrawEllipse(Solid(1, 1, 1, 0.25 + 0.55 * rng.Next()), null, new Point(x, y), size / 2 + 0.3, size / 2 + 0.3);
                }
                var ribbons = new (double b, double amp, double k, double speed, Brush c)[]
                {
                    (0.66, 0.07, 1.4, 1, Solid(0.15, 0.95, 0.60, 0.05)),
                    (0.74, 0.05, 1.1, -1, Solid(0.25, 0.70, 1.00, 0.042)),
                    (0.58, 0.04, 2.0, 2, Solid(0.65, 0.35, 1.00, 0.036)),
                };
                const int steps = 90;
                foreach (var r in ribbons)
                {
                    for (int layer = 0; layer < 9; layer++)
                    {
                        double off = layer * 0.012;
                        var pts = new List<Point>(2 * steps + 2);
                        for (int i = 0; i <= steps; i++)
                        {
                            double x = (double)i / steps;
                            double y = r.b + off + r.amp * Math.Sin(r.k * x * 2 * Math.PI + r.speed * t) + 0.02 * Math.Sin(5 * x * Math.PI + 2 * t);
                            pts.Add(new Point(x * w, h - y * h));
                        }
                        for (int i = steps; i >= 0; i--)
                        {
                            double x = (double)i / steps;
                            double y = r.b - 0.16 + off * 0.5 + r.amp * Math.Sin(r.k * x * 2 * Math.PI + r.speed * t);
                            pts.Add(new Point(x * w, h - y * h));
                        }
                        Polygon(dc, r.c, pts);
                    }
                }
                break;
            }
            case "colorFlow":
            {
                dc.DrawRectangle(FlowSky, null, full);
                var blobs = new (double a, double b, double p, Color c)[]
                {
                    (1, 2, 0.0, C(1.00, 0.30, 0.55, 0.55)),
                    (2, 1, 1.3, C(0.45, 0.35, 1.00, 0.55)),
                    (1, 1, 2.6, C(1.00, 0.60, 0.25, 0.45)),
                    (3, 2, 3.9, C(0.20, 0.70, 1.00, 0.45)),
                    (2, 3, 5.0, C(0.85, 0.30, 1.00, 0.40)),
                };
                foreach (var blob in blobs)
                {
                    double x = w * (0.5 + 0.32 * Math.Sin(blob.a * t + blob.p));
                    double y = h - h * (0.5 + 0.30 * Math.Cos(blob.b * t + blob.p * 0.7));
                    Glow(dc, x, y, h * 0.75, blob.c);
                }
                break;
            }
            case "starfield":
            {
                dc.DrawRectangle(StarSky, null, full);
                Glow(dc, w * (0.3 + 0.05 * Math.Sin(t)), h * 0.4, h * 0.7, C(0.35, 0.15, 0.6, 0.35));
                Glow(dc, w * (0.75 + 0.05 * Math.Cos(t)), h * 0.65, h * 0.6, C(0.1, 0.3, 0.6, 0.3));
                var rng = new SeededRandom(42);
                for (int i = 0; i < 650; i++)
                {
                    double depth = rng.Next();
                    double loops = depth > 0.7 ? 2 : 1;
                    double x = (rng.Next() + loops * t / (2 * Math.PI)) % 1 * w;
                    double y = rng.Next() * h;
                    double size = (1.4 + depth * 3.2) * s;
                    double twinkle = 0.55 + 0.45 * Math.Sin(((int)(rng.Next() * 4) + 1) * t + rng.Next() * 6.28);
                    double alpha = Math.Round(twinkle * (0.5 + 0.5 * depth) * 16) / 16;
                    dc.DrawEllipse(Solid(Math.Round((0.85 + 0.15 * depth) * 8) / 8, 0.92, 1, alpha), null, new Point(x, y), size / 2, size / 2);
                }
                break;
            }
            default:
            {
                dc.DrawRectangle(DuskSky, null, full);
                Glow(dc, w * 0.5, h * 0.58, h * 0.35, C(1, 0.75, 0.45, 0.55));
                dc.DrawEllipse(Solid(1, 0.85, 0.6, 0.95), null, new Point(w * 0.5, h * 0.58), h * 0.07, h * 0.07);
                var waves = new (double b, double amp, double k, double speed, Brush c)[]
                {
                    (0.40, 0.012, 3, 1, Solid(0.30, 0.18, 0.40, 0.9)),
                    (0.33, 0.016, 2, -1, Solid(0.20, 0.12, 0.32, 0.92)),
                    (0.25, 0.020, 4, 2, Solid(0.13, 0.08, 0.24, 0.95)),
                    (0.16, 0.024, 3, -2, Solid(0.08, 0.05, 0.16, 0.97)),
                    (0.07, 0.028, 2, 1, Solid(0.04, 0.03, 0.10, 1)),
                };
                const int steps = 160;
                foreach (var wave in waves)
                {
                    var pts = new List<Point>(steps + 3) { new(0, h) };
                    for (int i = 0; i <= steps; i++)
                    {
                        double x = (double)i / steps;
                        double y = wave.b + wave.amp * Math.Sin(wave.k * x * 2 * Math.PI + wave.speed * t)
                            + wave.amp * 0.4 * Math.Sin(7 * x * 2 * Math.PI - 2 * wave.speed * t);
                        pts.Add(new Point(x * w, h - y * h));
                    }
                    pts.Add(new Point(w, h));
                    Polygon(dc, wave.c, pts);
                }
                break;
            }
        }
    }
}
