using System;
using System.Collections.Generic;
using Avalonia.Threading;

namespace AgentAssistant;

/// <summary>
/// A tiny keyframe tween. Starting a new one with the same key cancels the previous one.
/// (Used instead of Avalonia's style animations to drive transform values directly from code.)
/// </summary>
public static class Tween
{
    private static readonly Dictionary<object, DispatcherTimer> Running = new();

    /// <param name="keys">Evenly spaced keyframe values, starting with the initial value.</param>
    /// <param name="ease">Whether each segment eases in and out.</param>
    public static void Run(object key, TimeSpan duration, double[] keys, Action<double> set, bool ease = true)
    {
        Cancel(key);
        if (keys.Length == 0) return;
        if (keys.Length == 1 || duration <= TimeSpan.Zero) { set(keys[^1]); return; }

        var start = DateTime.UtcNow;
        var timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) =>
        {
            double t = (DateTime.UtcNow - start).TotalMilliseconds / duration.TotalMilliseconds;
            if (t >= 1)
            {
                set(keys[^1]);
                Cancel(key);
                return;
            }
            double pos = t * (keys.Length - 1);
            int i = (int)pos;
            double f = pos - i;
            if (ease) f = f < 0.5 ? 2 * f * f : 1 - Math.Pow(-2 * f + 2, 2) / 2;
            set(keys[i] + (keys[i + 1] - keys[i]) * f);
        };
        Running[key] = timer;
        set(keys[0]);
        timer.Start();
    }

    public static void To(object key, TimeSpan duration, double from, double to, Action<double> set) =>
        Run(key, duration, new[] { from, to }, set);

    public static void Cancel(object key)
    {
        if (Running.Remove(key, out var t)) t.Stop();
    }
}
