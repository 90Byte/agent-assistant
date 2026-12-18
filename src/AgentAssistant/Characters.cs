using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Path = Avalonia.Controls.Shapes.Path;

namespace AgentAssistant;

/// <summary>A character drawn on screen. States: "idle", "alert", "done".</summary>
public interface ICharacter
{
    Control Visual { get; }
    void SetState(string state);
    void Stop();
    /// <summary>True if the character animates nagging itself (the window is not shaken).</summary>
    bool HandlesAttention => false;
    void Attention() { }
    /// <summary>Called when the display scale changes (bitmap characters pick an interpolation mode).</summary>
    void OnScaleChanged(double scale) { }
}

public static class PixelScaling
{
    /// <summary>Integer scales keep hard pixels (the pixel-art look); other scales are smoothed.</summary>
    public static void Apply(Control image, double scale)
    {
        bool integer = Math.Abs(scale - Math.Round(scale)) < 0.01;
        RenderOptions.SetBitmapInterpolationMode(image, integer ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality);
    }
}

public static class CharacterLoader
{
    public const string BuiltInName = "clipper";

    /// <summary>Character folders: settings/characters, characters next to the executable, characters in the repository root.</summary>
    public static IEnumerable<string> SearchDirs()
    {
        yield return System.IO.Path.Combine(AppConfig.Dir, "characters");
        var exeDir = AppContext.BaseDirectory;
        yield return System.IO.Path.Combine(exeDir, "characters");
        yield return System.IO.Path.GetFullPath(System.IO.Path.Combine(exeDir, "..", "characters"));
        yield return System.IO.Path.GetFullPath(System.IO.Path.Combine(exeDir, "..", "..", "characters"));
    }

    private static IEnumerable<string> AcsDirs() =>
        Platform.MsAgentCharsDir is { } d ? SearchDirs().Append(d) : SearchDirs();

    public static string? FindAcs(string name)
    {
        foreach (var dir in AcsDirs())
        {
            if (!Directory.Exists(dir)) continue;
            // macOS file systems may be case-sensitive, so compare by hand
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                if (f.EndsWith(".acs", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(System.IO.Path.GetFileNameWithoutExtension(f), name, StringComparison.OrdinalIgnoreCase))
                    return f;
            }
        }
        return null;
    }

    public static List<string> Available()
    {
        var names = new List<string> { BuiltInName };
        foreach (var dir in AcsDirs())
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var f in Directory.EnumerateFiles(dir))
            {
                if (!f.EndsWith(".acs", StringComparison.OrdinalIgnoreCase)) continue;
                var n = System.IO.Path.GetFileNameWithoutExtension(f);
                if (!names.Contains(n, StringComparer.OrdinalIgnoreCase)) names.Add(n);
            }
        }
        foreach (var dir in SearchDirs())
        {
            if (!Directory.Exists(dir)) continue;
            foreach (var sub in Directory.GetDirectories(dir))
            {
                var name = System.IO.Path.GetFileName(sub);
                if (name.StartsWith("_")) continue; // skip _template and the like
                if (File.Exists(System.IO.Path.Combine(sub, "character.json")) && !names.Contains(name, StringComparer.OrdinalIgnoreCase))
                    names.Add(name);
            }
        }
        return names;
    }

    public static ICharacter Load(string name, double scale, out string? error,
        Func<bool>? soundOn = null, bool reverseLayers = false)
    {
        error = null;
        if (!string.Equals(name, BuiltInName, StringComparison.OrdinalIgnoreCase))
        {
            var acs = FindAcs(name);
            if (acs != null)
            {
                try { return new AcsCharacter(AcsFile.Load(acs), scale, soundOn ?? (() => true), reverseLayers); }
                catch (Exception ex) { error = L.T("err.acsRead", name, ex.Message); }
            }
            if (error == null)
            {
                foreach (var dir in SearchDirs())
                {
                    var packDir = System.IO.Path.Combine(dir, name);
                    if (File.Exists(System.IO.Path.Combine(packDir, "character.json")))
                    {
                        try { return new ImageCharacter(packDir, scale); }
                        catch (Exception ex) { error = L.T("err.packLoad", name, ex.Message); break; }
                    }
                }
            }
            error ??= L.T("err.notFound", name);
        }
        // A user "clipper" pack takes precedence over the built-in one.
        foreach (var dir in SearchDirs())
        {
            var packDir = System.IO.Path.Combine(dir, BuiltInName);
            if (File.Exists(System.IO.Path.Combine(packDir, "character.json")))
            {
                try { return new ImageCharacter(packDir, scale); } catch { }
            }
        }
        return new VectorClipper(scale);
    }
}

/// <summary>The built-in paperclip drawn in code (Clipper, the default character).</summary>
public sealed class VectorClipper : ICharacter
{
    private readonly Canvas _canvas;
    private readonly TranslateTransform _pupilL = new(), _pupilR = new();
    private readonly MatrixTransform _eyeL = new(), _eyeR = new();
    private readonly MatrixTransform _browL = new(), _browR = new();
    private readonly (double x, double y) _eyeLc = (52, 67), _eyeRc = (78, 63), _browLc = (51, 45), _browRc = (79, 40);
    private double _browLift, _browTilt, _lookX, _lookY;
    private readonly DispatcherTimer _blinkTimer, _lookTimer;
    private readonly Random _rng = new();
    private string _state = "idle";

    public Control Visual { get; }

    public VectorClipper(double scale)
    {
        _canvas = new Canvas { Width = 134, Height = 190 };

        // A sheet of paper
        _canvas.Children.Add(new Polygon
        {
            Points = new List<Point> { new(6, 162), new(116, 152), new(126, 178), new(14, 188) },
            Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0xFD, 0xF2)),
            Stroke = new SolidColorBrush(Color.FromRgb(0xB9, 0xB6, 0x9E)),
            StrokeThickness = 1.2,
            StrokeJoin = PenLineJoin.Round,
        });
        var lineBrush = new SolidColorBrush(Color.FromArgb(0x90, 0x7A, 0xA7, 0xD8));
        foreach (var f in new[] { 0.28, 0.52, 0.76 })
        {
            _canvas.Children.Add(new Line
            {
                StartPoint = new Point(6 + 8 * f + 7, 162 + 26 * f - 0.6),
                EndPoint = new Point(116 + 10 * f - 7, 152 + 26 * f + 0.6),
                Stroke = lineBrush, StrokeThickness = 1,
            });
        }

        // The wire: stroked three times for a metal tube look
        const string wire = "M 76,132 L 76,72 A 8,8 0 0 0 60,72 L 60,148 A 15,15 0 0 0 90,148 L 90,52 A 25,25 0 0 0 40,52 L 40,160";
        _canvas.Children.Add(WirePath(wire, 8.5, new SolidColorBrush(Color.FromRgb(0x4E, 0x56, 0x63))));
        _canvas.Children.Add(WirePath(wire, 5.5, new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0.5, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0.5, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.FromRgb(0xE9, 0xEE, 0xF5), 0), new GradientStop(Color.FromRgb(0x9A, 0xA4, 0xB2), 1) },
        }));
        var hi = WirePath(wire, 1.6, new SolidColorBrush(Color.FromArgb(0xC0, 0xFF, 0xFF, 0xFF)));
        hi.RenderTransform = new TranslateTransform(-1.2, -0.8);
        _canvas.Children.Add(hi);

        AddEye(_eyeLc, _eyeL, _pupilL);
        AddEye(_eyeRc, _eyeR, _pupilR);
        AddBrow("M 41,49 Q 51,40 62,47", _browL);
        AddBrow("M 68,43 Q 79,35 90,44", _browR);
        UpdateBrows();

        _canvas.Effect = new DropShadowEffect { BlurRadius = 8, OffsetX = 1, OffsetY = 2, Opacity = 0.35 };

        Visual = new Viewbox
        {
            Width = _canvas.Width * scale,
            Height = _canvas.Height * scale,
            Child = _canvas,
            Stretch = Stretch.Uniform,
        };

        _blinkTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
        _blinkTimer.Tick += (_, _) =>
        {
            Blink();
            _blinkTimer.Interval = TimeSpan.FromSeconds(2.5 + _rng.NextDouble() * 4);
        };
        _blinkTimer.Start();

        _lookTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _lookTimer.Tick += (_, _) =>
        {
            if (_state == "idle") LookAt(_rng.NextDouble() * 6 - 3, _rng.NextDouble() * 5 - 2.5);
            _lookTimer.Interval = TimeSpan.FromSeconds(3 + _rng.NextDouble() * 5);
        };
        _lookTimer.Start();
    }

    private static Path WirePath(string data, double thickness, IBrush stroke) => new()
    {
        Data = Geometry.Parse(data),
        StrokeThickness = thickness,
        Stroke = stroke,
        StrokeLineCap = PenLineCap.Round,
        StrokeJoin = PenLineJoin.Round,
    };

    private void AddEye((double x, double y) c, MatrixTransform eye, TranslateTransform pupilMove)
    {
        var group = new Canvas { RenderTransform = eye, RenderTransformOrigin = RelativePoint.TopLeft };
        group.Children.Add(MakeEllipse(c.x, c.y, 10.5, 12.5, Brushes.White, new SolidColorBrush(Color.FromRgb(0x2B, 0x2B, 0x2B)), 1.6));
        var pupil = new Canvas { RenderTransform = pupilMove };
        pupil.Children.Add(MakeEllipse(c.x + 1, c.y + 2, 4.6, 5.2, new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x14)), null, 0));
        pupil.Children.Add(MakeEllipse(c.x + 2.5, c.y + 0.2, 1.4, 1.4, Brushes.White, null, 0));
        group.Children.Add(pupil);
        _canvas.Children.Add(group);
    }

    private void AddBrow(string data, MatrixTransform t)
    {
        _canvas.Children.Add(new Path
        {
            Data = Geometry.Parse(data),
            Stroke = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E)),
            StrokeThickness = 3.6,
            StrokeLineCap = PenLineCap.Round,
            RenderTransform = t,
            RenderTransformOrigin = RelativePoint.TopLeft,
        });
    }

    private static Ellipse MakeEllipse(double cx, double cy, double rx, double ry, IBrush fill, IBrush? stroke, double st)
    {
        var e = new Ellipse { Width = rx * 2, Height = ry * 2, Fill = fill };
        if (stroke != null) { e.Stroke = stroke; e.StrokeThickness = st; }
        Canvas.SetLeft(e, cx - rx);
        Canvas.SetTop(e, cy - ry);
        return e;
    }

    private static Matrix ScaleYAround(double s, double cy) => new(1, 0, 0, s, 0, cy * (1 - s));

    private static Matrix RotateAround(double deg, double cx, double cy, double dy) =>
        Matrix.CreateTranslation(-cx, -cy) * Matrix.CreateRotation(deg * Math.PI / 180) * Matrix.CreateTranslation(cx, cy + dy);

    private void UpdateBrows()
    {
        _browL.Matrix = RotateAround(-_browTilt, _browLc.x, _browLc.y, -_browLift);
        _browR.Matrix = RotateAround(_browTilt, _browRc.x, _browRc.y, -_browLift);
    }

    private void Blink()
    {
        Tween.Run((this, "blink"), TimeSpan.FromMilliseconds(180), new[] { 1, 0.08, 1 }, s =>
        {
            _eyeL.Matrix = ScaleYAround(s, _eyeLc.y);
            _eyeR.Matrix = ScaleYAround(s, _eyeRc.y);
        });
    }

    private void LookAt(double dx, double dy)
    {
        double x0 = _lookX, y0 = _lookY;
        Tween.Run((this, "look"), TimeSpan.FromMilliseconds(220), new[] { 0.0, 1.0 }, t =>
        {
            _lookX = x0 + (dx - x0) * t;
            _lookY = y0 + (dy - y0) * t;
            _pupilL.X = _pupilR.X = _lookX;
            _pupilL.Y = _pupilR.Y = _lookY;
        });
    }

    private void Brows(double lift, double tilt)
    {
        double l0 = _browLift, t0 = _browTilt;
        Tween.Run((this, "brow"), TimeSpan.FromMilliseconds(200), new[] { 0.0, 1.0 }, t =>
        {
            _browLift = l0 + (lift - l0) * t;
            _browTilt = t0 + (tilt - t0) * t;
            UpdateBrows();
        });
    }

    public void SetState(string state)
    {
        _state = state;
        if (state == "alert" || state == "done")
        {
            Brows(4, 7);
            LookAt(-3, -3.5); // look toward the balloon (top left)
            Blink();
        }
        else
        {
            Brows(0, 0);
            LookAt(0, 0);
        }
    }

    public void Stop()
    {
        _blinkTimer.Stop();
        _lookTimer.Stop();
        Tween.Cancel((this, "blink"));
        Tween.Cancel((this, "look"));
        Tween.Cancel((this, "brow"));
    }
}

/// <summary>
/// Image-based character pack. See characters/_template/character.json for the format.
/// Frames are PNG file names ("idle1.png") or sprite sheet coordinates ([x, y]).
/// </summary>
public sealed class ImageCharacter : ICharacter
{
    private sealed class StateDef
    {
        public List<IImage> Frames = new();
        public double Fps = 8;
        public bool Loop = true;
        public string? Then;
    }

    private readonly Image _image;
    private readonly Dictionary<string, StateDef> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _timer = new();
    private StateDef? _current;
    private int _frame;

    public Control Visual => _image;

    public ImageCharacter(string dir, double scale)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(System.IO.Path.Combine(dir, "character.json")),
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var root = doc.RootElement;
        int w = root.TryGetProperty("width", out var we) ? we.GetInt32() : 0;
        int h = root.TryGetProperty("height", out var he) ? he.GetInt32() : 0;
        double packScale = root.TryGetProperty("scale", out var se) ? se.GetDouble() : 1.0;

        Bitmap? sheet = null;
        if (root.TryGetProperty("sheet", out var sheetEl) && sheetEl.ValueKind == JsonValueKind.String)
            sheet = new Bitmap(System.IO.Path.Combine(dir, sheetEl.GetString()!));

        if (!root.TryGetProperty("states", out var states) || states.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("character.json has no \"states\".");

        foreach (var st in states.EnumerateObject())
        {
            var def = new StateDef();
            if (st.Value.TryGetProperty("fps", out var f)) def.Fps = Math.Max(0.1, f.GetDouble());
            if (st.Value.TryGetProperty("loop", out var l)) def.Loop = l.GetBoolean();
            if (st.Value.TryGetProperty("then", out var t)) def.Then = t.GetString();
            if (st.Value.TryGetProperty("frames", out var frames))
            {
                foreach (var fr in frames.EnumerateArray())
                {
                    if (fr.ValueKind == JsonValueKind.String)
                        def.Frames.Add(new Bitmap(System.IO.Path.Combine(dir, fr.GetString()!)));
                    else if (fr.ValueKind == JsonValueKind.Array && sheet != null && w > 0 && h > 0)
                        def.Frames.Add(new CroppedBitmap(sheet, new PixelRect(fr[0].GetInt32(), fr[1].GetInt32(), w, h)));
                }
            }
            if (def.Frames.Count > 0) _states[st.Name] = def;
        }
        if (!_states.ContainsKey("idle"))
            throw new InvalidDataException("An \"idle\" state with at least one frame is required.");

        var first = _states["idle"].Frames[0];
        double width = (w > 0 ? w : first.Size.Width) * packScale * scale;
        double height = (h > 0 ? h : first.Size.Height) * packScale * scale;
        _image = new Image { Width = width, Height = height, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapInterpolationMode(_image, BitmapInterpolationMode.None);

        _timer.Tick += (_, _) => Advance();
        SetState("idle");
    }

    public void SetState(string state)
    {
        if (!_states.TryGetValue(state, out var def) && !(state == "done" && _states.TryGetValue("alert", out def)))
            def = _states["idle"];
        _current = def;
        _frame = 0;
        _image.Source = def.Frames[0];
        _timer.Stop();
        if (def.Frames.Count > 1)
        {
            _timer.Interval = TimeSpan.FromSeconds(1.0 / def.Fps);
            _timer.Start();
        }
    }

    private void Advance()
    {
        if (_current == null) return;
        _frame++;
        if (_frame >= _current.Frames.Count)
        {
            if (_current.Loop) _frame = 0;
            else
            {
                _timer.Stop();
                if (_current.Then != null) SetState(_current.Then);
                return;
            }
        }
        _image.Source = _current.Frames[_frame];
    }

    public void Stop() => _timer.Stop();

    public void OnScaleChanged(double scale) => PixelScaling.Apply(_image, scale);
}
