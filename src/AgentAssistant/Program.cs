using System;
using System.IO;
using System.Text;
using System.Threading;
using Avalonia;

namespace AgentAssistant;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // Debug: AgentAssistant --acs-dump <file.acs> <output dir> [animations...]
        if (args.Length >= 3 && args[0] == "--acs-dump") return AcsDump(args);
        // Translation template: AgentAssistant --export-lang <language code> <output.json>
        if (args.Length >= 3 && args[0] == "--export-lang")
        {
            L.LoadExternal();
            L.Export(args[1], args[2]);
            return 0;
        }

        using var mutex = new Mutex(true, "AgentAssistant.SingleInstance", out bool created);
        if (!created) return 0; // already running

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = false })
            .LogToTrace();

    private static int AcsDump(string[] args)
    {
        var outDir = args[2];
        Directory.CreateDirectory(outDir);
        var log = new StringBuilder();
        try
        {
            var f = AcsFile.Load(args[1]);
            log.AppendLine($"name={f.Name} size={f.Width}x{f.Height} images={f.Images.Count} " +
                           $"animations={f.Animations.Count} sounds={f.Sounds.Count}");
            foreach (var (k, v) in f.States) log.AppendLine($"state {k}: {string.Join(", ", v)}");
            foreach (var a in f.Animations.Values)
                log.AppendLine($"anim {a.Name} frames={a.Frames.Count} transition={a.TransitionType} return={a.ReturnAnimation}");
            var names = args.Length > 3 ? args[3..] : new[] { "RestPose", "GetAttention", "Congratulate" };
            foreach (var n in names)
            {
                if (!f.Animations.TryGetValue(n, out var anim)) continue;
                var fr = anim.Frames.Find(x => x.Images.Count > 0);
                if (fr == null) continue;
                WriteBmp(Path.Combine(outDir, n + ".bmp"), f.Composite(fr), f.Width, f.Height);
            }
        }
        catch (Exception ex)
        {
            log.AppendLine("ERROR " + ex);
        }
        File.WriteAllText(Path.Combine(outDir, "dump.txt"), log.ToString());
        return 0;
    }

    /// <summary>Saves 32-bit BGRA as a BMP (for inspection without UI).</summary>
    private static void WriteBmp(string path, byte[] bgra, int w, int h)
    {
        using var bw = new BinaryWriter(File.Create(path));
        int size = w * h * 4;
        bw.Write((byte)'B'); bw.Write((byte)'M'); bw.Write(54 + size); bw.Write(0); bw.Write(54);
        bw.Write(40); bw.Write(w); bw.Write(-h); bw.Write((short)1); bw.Write((short)32); bw.Write(0); bw.Write(size);
        bw.Write(2835); bw.Write(2835); bw.Write(0); bw.Write(0);
        bw.Write(bgra);
    }
}
