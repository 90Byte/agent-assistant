using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Avalonia.Controls;

namespace AgentAssistant;

/// <summary>Windows / macOS differences: sound, autostart, opening folders/URLs, overlay window behavior.</summary>
public static class Platform
{
    // ---------------- Sound ----------------

    private static GCHandle _pinned; // Windows: pins the WAV buffer during async playback

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW", CharSet = CharSet.Unicode)]
    private static extern bool PlaySoundFile(string? pszSound, IntPtr hmod, uint fdwSound);

    [DllImport("winmm.dll", EntryPoint = "PlaySoundW")]
    private static extern bool PlaySoundMem(IntPtr pszSound, IntPtr hmod, uint fdwSound);

    [DllImport("user32.dll")]
    private static extern bool MessageBeep(uint uType);

    private const uint SND_ASYNC = 0x1, SND_NODEFAULT = 0x2, SND_MEMORY = 0x4, SND_FILENAME = 0x20000;

    /// <summary>System notification sound.</summary>
    public static void PlayAlert()
    {
        try
        {
            if (OperatingSystem.IsWindows()) MessageBeep(0x30); // MB_ICONEXCLAMATION
            else if (OperatingSystem.IsMacOS()) Run("afplay", "/System/Library/Sounds/Glass.aiff");
        }
        catch { }
    }

    public static void PlayFile(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows()) PlaySoundFile(path, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT);
            else if (OperatingSystem.IsMacOS()) Run("afplay", path);
        }
        catch { }
    }

    private static readonly ConcurrentDictionary<string, string> _wavCache = new();

    /// <summary>Plays WAV data from memory (.acs character sounds).</summary>
    public static void PlayWav(byte[] wav)
    {
        if (wav.Length == 0) return;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                PlaySoundMem(IntPtr.Zero, IntPtr.Zero, 0); // stop the previous sound before freeing its memory
                if (_pinned.IsAllocated) _pinned.Free();
                _pinned = GCHandle.Alloc(wav, GCHandleType.Pinned);
                PlaySoundMem(_pinned.AddrOfPinnedObject(), IntPtr.Zero, SND_MEMORY | SND_ASYNC | SND_NODEFAULT);
            }
            else if (OperatingSystem.IsMacOS())
            {
                var key = Convert.ToHexString(SHA1.HashData(wav));
                var path = _wavCache.GetOrAdd(key, k =>
                {
                    var dir = Path.Combine(Path.GetTempPath(), "agentassistant-sounds");
                    Directory.CreateDirectory(dir);
                    var p = Path.Combine(dir, k + ".wav");
                    if (!File.Exists(p)) File.WriteAllBytes(p, wav);
                    return p;
                });
                Run("afplay", path);
            }
        }
        catch { }
    }

    private static void Run(string file, string arg)
    {
        var psi = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add(arg);
        Process.Start(psi)?.Dispose();
    }

    // ---------------- Opening things ----------------

    public static void OpenUrl(string url)
    {
        try
        {
            if (OperatingSystem.IsMacOS()) Run("open", url);
            else Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }

    public static void OpenFolder(string dir)
    {
        try
        {
            Directory.CreateDirectory(dir);
            if (OperatingSystem.IsMacOS()) Run("open", dir);
            else Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
        }
        catch { }
    }

    public static string FileManagerName => L.T(OperatingSystem.IsMacOS() ? "fm.mac" : "fm.win");

    // ---------------- Start at login ----------------

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "AgentAssistant";
    private const string LaunchAgentLabel = "com.agentassistant.app";

    private static string LaunchAgentPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "LaunchAgents", LaunchAgentLabel + ".plist");

    /// <summary>macOS: the .app bundle path if the executable lives inside one.</summary>
    public static string? MacAppBundle()
    {
        var exe = Environment.ProcessPath;
        if (exe == null) return null;
        var dir = Path.GetDirectoryName(exe);              // .../AgentAssistant.app/Contents/MacOS
        var contents = dir == null ? null : Path.GetDirectoryName(dir);
        var bundle = contents == null ? null : Path.GetDirectoryName(contents);
        return bundle != null && bundle.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? bundle : null;
    }

    public static bool AutostartSupported => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    public static bool IsAutostart()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(RunName) != null;
            }
            if (OperatingSystem.IsMacOS()) return File.Exists(LaunchAgentPath);
        }
        catch { }
        return false;
    }

    public static void SetAutostart(bool on)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
                if (on) key.SetValue(RunName, $"\"{Environment.ProcessPath}\"");
                else if (key.GetValue(RunName) != null) key.DeleteValue(RunName);
            }
            else if (OperatingSystem.IsMacOS())
            {
                if (!on) { File.Delete(LaunchAgentPath); return; }
                var bundle = MacAppBundle();
                string args = bundle != null
                    ? $"<string>/usr/bin/open</string><string>-g</string><string>-a</string><string>{Escape(bundle)}</string>"
                    : $"<string>{Escape(Environment.ProcessPath ?? "")}</string>";
                Directory.CreateDirectory(Path.GetDirectoryName(LaunchAgentPath)!);
                File.WriteAllText(LaunchAgentPath, $"""
                    <?xml version="1.0" encoding="UTF-8"?>
                    <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                    <plist version="1.0">
                    <dict>
                      <key>Label</key><string>{LaunchAgentLabel}</string>
                      <key>ProgramArguments</key><array>{args}</array>
                      <key>RunAtLoad</key><true/>
                    </dict>
                    </plist>
                    """);
            }
        }
        catch { }
    }

    private static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    // ---------------- Overlay window ----------------

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("/usr/lib/libobjc.dylib")] private static extern IntPtr sel_registerName(string name);
    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")] private static extern IntPtr MsgSend(IntPtr obj, IntPtr sel);
    [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")] private static extern void MsgSendNUInt(IntPtr obj, IntPtr sel, nuint arg);

    /// <summary>
    /// Windows: hide from Alt+Tab and never steal focus when clicked.
    /// macOS: show on every Space and over full-screen apps.
    /// </summary>
    public static void ConfigureOverlay(Window w)
    {
        try
        {
            var h = w.TryGetPlatformHandle();
            if (h == null) return;
            if (OperatingSystem.IsWindows())
            {
                const int GWL_EXSTYLE = -20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
                var ex = GetWindowLong(h.Handle, GWL_EXSTYLE);
                SetWindowLong(h.Handle, GWL_EXSTYLE, ex | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
            }
            else if (OperatingSystem.IsMacOS())
            {
                IntPtr nsWindow = h.Handle;
                if (h.HandleDescriptor == "NSView") nsWindow = MsgSend(h.Handle, sel_registerName("window"));
                if (nsWindow == IntPtr.Zero) return;
                const nuint CanJoinAllSpaces = 1 << 0, Stationary = 1 << 4, FullScreenAuxiliary = 1 << 8;
                MsgSendNUInt(nsWindow, sel_registerName("setCollectionBehavior:"), CanJoinAllSpaces | Stationary | FullScreenAuxiliary);
            }
        }
        catch { }
    }

    /// <summary>The MS Agent character folder, if MS Agent is installed (Windows only).</summary>
    public static string? MsAgentCharsDir => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "msagent", "chars")
        : null;
}
