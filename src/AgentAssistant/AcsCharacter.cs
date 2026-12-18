using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;

namespace AgentAssistant;

/// <summary>
/// Plays an .acs character following the MS Agent rules:
/// frame durations, probabilistic branches, exit branches, return animations and frame sounds.
///   idle  : now and then plays a random animation from the IdlingLevel1-3 states
///   alert : GetAttention (also when nagging)
///   done  : Congratulate
/// </summary>
public sealed class AcsCharacter : ICharacter
{
    private readonly AcsFile _f;
    private readonly Image _image;
    private readonly DispatcherTimer _frameTimer = new();
    private readonly DispatcherTimer _idleTimer = new();
    private readonly Random _rng = new();
    private readonly Dictionary<AcsFrame, Bitmap> _cache = new();
    private readonly Queue<string> _queue = new();
    private readonly Func<bool> _soundOn;
    private readonly int _w, _h;

    private AcsAnimation? _cur;
    private int _idx;
    private bool _exiting;
    private bool _playingReturn;
    private string _mode = "idle";
    private bool _stopped;

    public Control Visual => _image;
    public bool HandlesAttention => true;
    public string DisplayName => string.IsNullOrEmpty(_f.Name) ? "ACS" : _f.Name;

    private readonly bool _reverseLayers;

    public AcsCharacter(AcsFile file, double scale, Func<bool> soundOn, bool reverseLayers = false)
    {
        _f = file;
        _reverseLayers = reverseLayers;
        _soundOn = soundOn;
        _w = Math.Max(1, file.Width);
        _h = Math.Max(1, file.Height);
        _image = new Image { Width = _w * scale, Height = _h * scale, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapInterpolationMode(_image, BitmapInterpolationMode.None);

        _frameTimer.Tick += (_, _) => { _frameTimer.Stop(); Advance(); };
        _idleTimer.Tick += (_, _) => { _idleTimer.Stop(); IdleTick(); };

        // Initial look: first RestPose frame, then the Show animation
        var rest = Find("RestPose") ?? _f.Animations.Values.FirstOrDefault(a => a.Frames.Any(fr => fr.Images.Count > 0));
        var firstFrame = rest?.Frames.FirstOrDefault(fr => fr.Images.Count > 0);
        if (firstFrame != null) _image.Source = Render(firstFrame);
        Request(FromState("showing") ?? "Show", "Greeting", "Greet");
    }

    // ---------------- Public interface ----------------

    public void SetState(string state)
    {
        _mode = state;
        switch (state)
        {
            case "alert":
                Request("GetAttention", "Alert", "Wave", "Greeting", "Greet", "Surprised");
                break;
            case "done":
                Request("Congratulate", "Congratulate_2", "Pleased", "GetAttention", "Wave");
                break;
            default:
                Request("RestPose");
                break;
        }
    }

    public void OnScaleChanged(double scale) => PixelScaling.Apply(_image, scale);

    public void Attention() => Request("GetAttention", "Alert", "Wave", "Surprised");

    public void Stop()
    {
        _stopped = true;
        _frameTimer.Stop();
        _idleTimer.Stop();
    }

    // ---------------- Playback ----------------

    private AcsAnimation? Find(string name) => _f.Animations.TryGetValue(name, out var a) ? a : null;

    private string? FromState(string state)
    {
        if (!_f.States.TryGetValue(state, out var list)) return null;
        var valid = list.Where(n => _f.Animations.ContainsKey(n)).ToList();
        return valid.Count == 0 ? null : valid[_rng.Next(valid.Count)];
    }

    /// <summary>Requests the first existing animation among the candidates. A running animation is exited gracefully first.</summary>
    private void Request(params string?[] candidates)
    {
        if (_stopped) return;
        var name = candidates.FirstOrDefault(c => c != null && _f.Animations.ContainsKey(c));
        if (name == null) return;
        _queue.Clear();
        _queue.Enqueue(name);
        _idleTimer.Stop();
        if (_cur == null) PlayNext();
        else _exiting = true;
    }

    private void PlayNext()
    {
        _cur = null;
        while (_queue.Count > 0)
        {
            var a = Find(_queue.Dequeue());
            if (a != null && a.PlayableLength > 0)
            {
                Start(a, isReturn: false);
                return;
            }
        }
        ScheduleIdle();
    }

    private void Start(AcsAnimation a, bool isReturn)
    {
        _cur = a;
        _idx = 0;
        _exiting = false;
        _playingReturn = isReturn;
        ShowFrame();
    }

    private void ShowFrame()
    {
        if (_cur == null) return;
        var fr = _cur.Frames[_idx];
        if (fr.Images.Count > 0) _image.Source = Render(fr);
        if (fr.SoundIndex >= 0) PlaySound(fr.SoundIndex);

        if (_idx >= _cur.PlayableLength - 1 && !(_exiting && fr.ExitFrame >= 0))
        {
            // Last frame: show it for its duration, then finish
            _frameTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(fr.DurationMs, 1));
            _idx = int.MaxValue;
            _frameTimer.Start();
            return;
        }
        _frameTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(fr.DurationMs, 10));
        _frameTimer.Start();
    }

    private void Advance()
    {
        if (_cur == null || _stopped) return;
        if (_idx == int.MaxValue) { Finish(); return; }

        var fr = _cur.Frames[_idx];
        int next;
        if (_exiting)
        {
            if (fr.ExitFrame >= 0 && fr.ExitFrame < _cur.Frames.Count && fr.ExitFrame != _idx) next = fr.ExitFrame;
            else if (_cur.TransitionType == 1 && fr.ExitFrame < 0) { Finish(); return; }
            else { Finish(); return; }
        }
        else
        {
            next = _idx + 1;
            if (fr.Branches.Count > 0)
            {
                double rnd = _rng.NextDouble() * 100;
                foreach (var b in fr.Branches)
                {
                    if (rnd <= b.Probability) { next = b.FrameIndex; break; }
                    rnd -= b.Probability;
                }
            }
        }
        if (next < 0 || next >= _cur.PlayableLength) { Finish(); return; }
        _idx = next;
        ShowFrame();
    }

    private void Finish()
    {
        var done = _cur;
        _cur = null;
        _exiting = false;
        // Return to the rest pose through the return animation
        if (done != null && !_playingReturn && done.TransitionType == 0 && done.ReturnAnimation != null
            && !string.Equals(done.ReturnAnimation, done.Name, StringComparison.OrdinalIgnoreCase))
        {
            var ret = Find(done.ReturnAnimation);
            if (ret != null && ret.PlayableLength > 0)
            {
                Start(ret, isReturn: true);
                return;
            }
        }
        PlayNext();
    }

    private void ScheduleIdle()
    {
        if (_stopped) return;
        double secs = _mode == "idle" ? 8 + _rng.NextDouble() * 12 : 6 + _rng.NextDouble() * 8;
        _idleTimer.Interval = TimeSpan.FromSeconds(secs);
        _idleTimer.Start();
    }

    private void IdleTick()
    {
        double r = _rng.NextDouble();
        string? name = r < 0.7 ? FromState("idlinglevel1")
                     : r < 0.95 ? FromState("idlinglevel2") ?? FromState("idlinglevel1")
                     : FromState("idlinglevel3") ?? FromState("idlinglevel1");
        name ??= _f.Animations.Keys.Where(k => k.StartsWith("Idle", StringComparison.OrdinalIgnoreCase))
                                   .OrderBy(_ => _rng.Next()).FirstOrDefault();
        if (name != null) Request(name);
        else ScheduleIdle();
    }

    // ---------------- Rendering / sound ----------------

    private Bitmap Render(AcsFrame fr)
    {
        if (_cache.TryGetValue(fr, out var cached)) return cached;
        var px = _f.Composite(fr, _reverseLayers);
        var wb = new WriteableBitmap(new PixelSize(_w, _h), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var fb = wb.Lock())
        {
            for (int y = 0; y < _h; y++)
                Marshal.Copy(px, y * _w * 4, fb.Address + y * fb.RowBytes, _w * 4);
        }
        _cache[fr] = wb;
        return wb;
    }

    private void PlaySound(int index)
    {
        if (!_soundOn() || index >= _f.Sounds.Count) return;
        Platform.PlayWav(_f.Sounds[index]);
    }
}
