using System;
using System.Reflection;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace AgentAssistant;

public sealed class AgentNotification
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N")[..12];
    public string Title { get; init; } = "";
    public string Message { get; init; } = "";
    public string Source { get; init; } = "";
    public string Kind { get; init; } = "info";
    public string? Session { get; init; }
    public string? Project { get; init; }
    public DateTime Received { get; init; } = DateTime.Now;
    /// <summary>Balloon buttons (only for the app's own notifications).</summary>
    public List<(string Label, Action Act)>? Actions { get; init; }
}

public sealed class Controller : IDisposable
{
    /// <summary>Source of the app's own messages (guide, errors, test).</summary>
    public const string AppSource = "assistant";

    public static readonly string Version =
        (typeof(Controller).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0")
        .Split('+')[0];
    /// <summary>
    /// The guide links to a neutral web search instead of a specific download site:
    /// the files are Microsoft's, and third-party mirrors are not authorized redistributors.
    /// </summary>
    public const string GuideSearchUrl = "https://www.google.com/search?q=Microsoft+Agent+characters+.acs";

    private readonly Application _app;
    private readonly IClassicDesktopStyleApplicationLifetime _lifetime;
    private readonly AppConfig _config;
    private readonly List<AgentNotification> _queue = new(); // [0] = currently shown
    private OverlayWindow _window = null!;
    private TrayIcon? _tray;
    private NotifyServer? _server;
    private readonly DispatcherTimer _nagTimer = new();
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private bool _userHidden;

    public Controller(Application app, IClassicDesktopStyleApplicationLifetime lifetime, AppConfig config)
    {
        _app = app;
        _lifetime = lifetime;
        _config = config;
    }

    public void Start()
    {
        PixelPoint? anchor = _config.AnchorRight is double r && _config.AnchorBottom is double b
            ? new PixelPoint((int)r, (int)b) : null;
        _window = new OverlayWindow(anchor);
        _window.EnsureAnchor();
        _window.ScaleWheel += s => SetCharacterScale(s, fromWheel: true);
        _window.SetCharacter(LoadCharacter(_config.Character, out var loadError));
        _window.BalloonClicked += DismissCurrent;
        _window.DragFinished += () => { _saveTimer.Stop(); _saveTimer.Start(); };
        _saveTimer.Tick += (_, _) =>
        {
            _saveTimer.Stop();
            _config.AnchorRight = _window.Anchor.X;
            _config.AnchorBottom = _window.Anchor.Y;
            _config.Save();
        };
        _window.BuildContextMenu = BuildContextMenu;
        _window.FilesDropped += ImportCharacters;
        _nagTimer.Tick += (_, _) => Nag();

        SetupTray();
        if (!_config.HideWhenIdle) _window.Show();

        try
        {
            _server = new NotifyServer(_config.Port, Handle);
            _server.Start();
        }
        catch (Exception ex)
        {
            Info("error", L.T("err.port.title"), L.T("err.port.message", _config.Port, ex.Message));
        }

        if (loadError != null) Info("error", L.T("err.load"), loadError);
        if (!_config.GuideShown)
        {
            _config.GuideShown = true;
            _config.Save();
            ShowGuide();
        }
    }

    private ICharacter LoadCharacter(string name, out string? error)
    {
        // Scaling is applied by the window (LayoutTransform), so load the character at its natural size
        var c = CharacterLoader.Load(name, 1.0, out error,
            () => _config.Sound && _config.CharacterSounds, _config.AcsReverseLayers);
        _window?.SetScale(_config.ScaleFor(name, c is AcsCharacter));
        return c;
    }

    private bool CurrentIsAcs => CharacterLoader.FindAcs(_config.Character) != null;

    private void SetCharacterScale(double scale, bool fromWheel = false)
    {
        scale = Math.Clamp(scale, AppConfig.MinScale, AppConfig.MaxScale);
        _config.CharacterScales[_config.Character] = scale;
        if (!fromWheel) _window.SetScale(scale);
        _saveTimer.Stop();
        _saveTimer.Start();
        UpdateTray();
    }

    private static readonly double[] ScalePresets = { 0.75, 1.0, 1.25, 1.5, 2.0, 2.5, 3.0 };

    private void Info(string kind, string title, string message) =>
        Add(new AgentNotification { Source = AppSource, Kind = kind, Title = title, Message = message });

    // ---------------- HTTP ----------------

    private (int, string) Handle(string method, string path, string body)
    {
        try
        {
            if (method == "GET" && path == "/health")
            {
                int count = Dispatcher.UIThread.Invoke(() => _queue.Count);
                return (200, $"{{\"ok\":true,\"app\":\"agent-assistant\",\"version\":\"{Version}\",\"pending\":{count}}}");
            }
            if (method == "POST" && path == "/notify")
            {
                var n = ParseNotification(body);
                Dispatcher.UIThread.Invoke(() => Add(n));
                return (200, $"{{\"ok\":true,\"id\":\"{n.Id}\"}}");
            }
            if (method == "POST" && path == "/clear")
            {
                var obj = string.IsNullOrWhiteSpace(body) ? new JsonObject() : JsonNode.Parse(body) as JsonObject ?? new JsonObject();
                string? session = obj["session"]?.GetValue<string>();
                string? id = obj["id"]?.GetValue<string>();
                int removed = Dispatcher.UIThread.Invoke(() => Clear(session, id));
                return (200, $"{{\"ok\":true,\"removed\":{removed}}}");
            }
            return (404, "{\"ok\":false,\"error\":\"not found\"}");
        }
        catch (Exception ex)
        {
            return (400, JsonSerializer.Serialize(new { ok = false, error = ex.Message }));
        }
    }

    private static AgentNotification ParseNotification(string body)
    {
        var obj = JsonNode.Parse(body) as JsonObject ?? throw new FormatException("JSON object required");
        string Get(string k) => obj[k] is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
        string message = Get("message");
        if (message.Length > 2000) message = message[..2000] + "…";
        string kind = Get("kind");
        return new AgentNotification
        {
            Title = Truncate(Get("title"), 200),
            Message = message,
            Source = Truncate(Get("source"), 40),
            Kind = string.IsNullOrEmpty(kind) ? "info" : kind,
            Session = NullIfEmpty(Get("session")),
            Project = NullIfEmpty(Truncate(Get("project"), 80)),
        };
    }

    private static string Truncate(string s, int n) => s.Length > n ? s[..n] : s;
    private static string? NullIfEmpty(string s) => string.IsNullOrEmpty(s) ? null : s;

    // ---------------- Queue ----------------

    private void Add(AgentNotification n)
    {
        // A new notification replaces the previous one from the same session (one per session)
        if (n.Session != null) _queue.RemoveAll(x => x.Session == n.Session);
        _queue.Insert(0, n);
        _userHidden = false;
        Refresh();
        _window.Attention(nag: false);
        if (n.Source != AppSource) PlaySound();
        RestartNag();
        UpdateTray();
    }

    private void DismissCurrent()
    {
        if (_queue.Count > 0) _queue.RemoveAt(0);
        AfterChange();
    }

    private int Clear(string? session, string? id)
    {
        int removed;
        if (session == null && id == null) { removed = _queue.Count; _queue.Clear(); }
        else removed = _queue.RemoveAll(x => (session != null && x.Session == session) || (id != null && x.Id == id));
        if (removed > 0) AfterChange();
        return removed;
    }

    private void DismissGuide()
    {
        _queue.RemoveAll(x => x.Source == AppSource && x.Actions != null);
        AfterChange();
    }

    private void AfterChange()
    {
        Refresh();
        RestartNag();
        UpdateTray();
    }

    private void Refresh()
    {
        if (_queue.Count > 0)
        {
            _window.ShowNotification(_queue[0], _queue.Count);
        }
        else
        {
            _window.ShowIdle();
            if (_config.HideWhenIdle || _userHidden) _window.Hide();
        }
    }

    private void RestartNag()
    {
        _nagTimer.Stop();
        if (_queue.Count > 0 && _config.NagIntervalSeconds > 0)
        {
            _nagTimer.Interval = TimeSpan.FromSeconds(_config.NagIntervalSeconds);
            _nagTimer.Start();
        }
    }

    private void Nag()
    {
        if (_queue.Count == 0) { _nagTimer.Stop(); return; }
        if (_queue.All(x => x.Source == AppSource)) return; // do not nag about the app's own messages
        _userHidden = false;
        _window.BringToFront();
        _window.Attention(nag: true);
        if (_config.NagSound) PlaySound();
    }

    private void PlaySound()
    {
        if (!_config.Sound) return;
        if (!string.IsNullOrEmpty(_config.SoundFile) && File.Exists(_config.SoundFile)) Platform.PlayFile(_config.SoundFile);
        else Platform.PlayAlert();
    }

    private void TestNotification()
    {
        Add(new AgentNotification
        {
            Source = "claude",
            Kind = "request",
            Title = L.T("test.title"),
            Message = L.T("test.message"),
            Project = "test",
        });
    }

    private void ToggleVisible()
    {
        if (_window.IsVisible) { _userHidden = true; _window.Hide(); }
        else { _userHidden = false; _window.BringToFront(); }
        UpdateTray();
    }

    private void SwitchCharacter(string name)
    {
        _config.Character = name;
        _config.Save();
        _window.SetCharacter(LoadCharacter(name, out var err));
        if (err != null) Info("error", L.T("err.load"), err);
        Refresh();
        UpdateTray();
    }

    private void Toggle(Action<bool> set, bool current)
    {
        set(!current);
        _config.Save();
        Refresh();
        UpdateTray();
    }

    // ---------------- Importing original characters ----------------

    private void ShowGuide()
    {
        string where = L.T(OperatingSystem.IsMacOS() ? "guide.where.menubar" : "guide.where.tray");
        Add(new AgentNotification
        {
            Source = AppSource,
            Kind = "info",
            Title = L.T("guide.title"),
            Message = L.T("guide.message", where),
            Actions = new()
            {
                (L.T("guide.btn.search"), () => Platform.OpenUrl(GuideSearchUrl)),
                (L.T("guide.btn.pick"), () => _ = PickCharacterFiles()),
                (L.T("guide.btn.later"), DismissGuide),
            },
        });
    }

    private async Task PickCharacterFiles()
    {
        try
        {
            if (!_window.IsVisible) _window.BringToFront();
            var sp = _window.StorageProvider;
            IStorageFolder? start = null;
            var dl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            if (Directory.Exists(dl)) start = await sp.TryGetFolderFromPathAsync(dl);
            var files = await sp.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = L.T("pick.title"),
                AllowMultiple = true,
                SuggestedStartLocation = start,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType(L.T("pick.filter")) { Patterns = new[] { "*.acs", "*.ACS" } },
                    FilePickerFileTypes.All,
                },
            });
            var paths = files.Select(f => f.TryGetLocalPath()).Where(p => p != null).Cast<string>().ToArray();
            if (paths.Length > 0) ImportCharacters(paths);
        }
        catch (Exception ex)
        {
            Info("error", L.T("err.pick"), ex.Message);
        }
    }

    /// <summary>Copies .acs files into settings/characters and switches to the last one.</summary>
    private void ImportCharacters(string[] files)
    {
        string? last = null;
        var errors = new List<string>();
        foreach (var file in files)
        {
            if (!file.EndsWith(".acs", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add(L.T("err.onlyAcs", Path.GetFileName(file)) +
                           (file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? L.T("err.unzip") : ""));
                continue;
            }
            try
            {
                AcsFile.Load(file); // make sure it parses first
                var dir = Path.Combine(AppConfig.Dir, "characters");
                Directory.CreateDirectory(dir);
                var dest = Path.Combine(dir, Path.GetFileName(file));
                if (!string.Equals(Path.GetFullPath(file), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
                    File.Copy(file, dest, overwrite: true);
                last = Path.GetFileNameWithoutExtension(file);
            }
            catch (Exception ex)
            {
                errors.Add($"{Path.GetFileName(file)}: {ex.Message}");
            }
        }
        if (last != null)
        {
            DismissGuide();
            SwitchCharacter(last);
        }
        if (errors.Count > 0) Info("error", L.T("err.import"), string.Join("\n", errors));
    }

    // ---------------- Menu (right-click on the character) ----------------

    private IEnumerable<Control> BuildContextMenu()
    {
        MenuItem Item(string header, Action act, bool? check = null)
        {
            var mi = new MenuItem { Header = header };
            if (check.HasValue) { mi.ToggleType = MenuItemToggleType.CheckBox; mi.IsChecked = check.Value; }
            mi.Click += (_, _) => act();
            return mi;
        }
        if (_queue.Count > 0) yield return Item(L.T("menu.clearAll", _queue.Count), () => Clear(null, null));
        yield return Item(L.T("menu.test"), TestNotification);
        var chars = new MenuItem { Header = L.T("menu.character") };
        foreach (var name in CharacterLoader.Available())
        {
            var n = name;
            chars.Items.Add(Item(CharLabel(n), () => SwitchCharacter(n), IsCurrentChar(n)));
        }
        chars.Items.Add(new Separator());
        chars.Items.Add(Item(L.T("menu.importAcs"), () => _ = PickCharacterFiles()));
        chars.Items.Add(Item(L.T("menu.guide"), ShowGuide));
        yield return chars;
        var size = new MenuItem { Header = L.T("menu.size") };
        foreach (var p in ScalePresets)
        {
            var v = p;
            size.Items.Add(Item($"{v * 100:0}%", () => SetCharacterScale(v), Math.Abs(_window.CharacterScale - v) < 0.01));
        }
        size.Items.Add(new Separator());
        size.Items.Add(new MenuItem { Header = L.T(OperatingSystem.IsMacOS() ? "menu.size.hint.mac" : "menu.size.hint"), IsEnabled = false });
        yield return size;
        var langs = new MenuItem { Header = L.T("menu.language") };
        foreach (var (code, label) in LanguageChoices())
        {
            var c = code;
            langs.Items.Add(Item(label, () => SetLanguage(c), string.Equals(_config.Language, c, StringComparison.OrdinalIgnoreCase)));
        }
        yield return langs;
        yield return Item(L.T("menu.sound"), () => Toggle(v => _config.Sound = v, _config.Sound), _config.Sound);
        yield return Item(L.T("menu.hideWhenIdle"), () => Toggle(v => _config.HideWhenIdle = v, _config.HideWhenIdle), _config.HideWhenIdle);
        yield return new Separator();
        yield return Item(L.T("menu.hide"), ToggleVisible);
        yield return Item(L.T("menu.openConfig"), () => Platform.OpenFolder(AppConfig.Dir));
        yield return Item(L.T("menu.quit"), Quit);
    }

    private static string CharLabel(string name) =>
        string.Equals(name, CharacterLoader.BuiltInName, StringComparison.OrdinalIgnoreCase) ? L.T("char.builtin") : name;

    private bool IsCurrentChar(string name) => string.Equals(name, _config.Character, StringComparison.OrdinalIgnoreCase);

    private static IEnumerable<(string Code, string Label)> LanguageChoices()
    {
        yield return (L.Auto, L.T("lang.auto"));
        foreach (var (code, name) in L.Available()) yield return (code, name);
    }

    private void SetLanguage(string code)
    {
        _config.Language = code;
        _config.Save();
        L.Apply(code);
        // Rebuild the guide balloon in the new language
        if (_queue.RemoveAll(x => x.Source == AppSource && x.Actions != null) > 0) ShowGuide();
        Refresh();
        UpdateTray();
    }

    // ---------------- Tray / menu bar ----------------

    private void SetupTray()
    {
        try
        {
            _tray = new TrayIcon { Icon = TrayIconImage.Create(), ToolTipText = "Agent Assistant", IsVisible = true };
            _tray.Clicked += (_, _) => { if (!OperatingSystem.IsMacOS()) ToggleVisible(); };
            TrayIcon.SetIcons(_app, new TrayIcons { _tray });
            UpdateTray();
        }
        catch
        {
            // Without a tray icon everything is still reachable from the character's context menu.
        }
    }

    private void UpdateTray()
    {
        if (_tray == null) return;
        _tray.ToolTipText = _queue.Count > 0 ? L.T("tray.pending", _queue.Count) : "Agent Assistant";

        NativeMenuItem Item(string text, Action act, bool? check = null)
        {
            var mi = new NativeMenuItem(text);
            if (check.HasValue) { mi.ToggleType = NativeMenuItemToggleType.CheckBox; mi.IsChecked = check.Value; }
            mi.Click += (_, _) => Dispatcher.UIThread.Post(act);
            return mi;
        }

        var menu = new NativeMenu();
        menu.Add(Item(L.T(_window.IsVisible ? "menu.hideCharacter" : "menu.showCharacter"), ToggleVisible));
        menu.Add(Item(L.T("menu.test"), TestNotification));
        if (_queue.Count > 0) menu.Add(Item(L.T("menu.clearAll", _queue.Count), () => Clear(null, null)));
        menu.Add(new NativeMenuItemSeparator());

        var charsMenu = new NativeMenu();
        foreach (var name in CharacterLoader.Available())
        {
            var n = name;
            charsMenu.Add(Item(CharLabel(n), () => SwitchCharacter(n), IsCurrentChar(n)));
        }
        charsMenu.Add(new NativeMenuItemSeparator());
        charsMenu.Add(Item(L.T("menu.importAcs"), () => _ = PickCharacterFiles()));
        menu.Add(new NativeMenuItem(L.T("menu.character")) { Menu = charsMenu });
        var sizeMenu = new NativeMenu();
        foreach (var p in ScalePresets)
        {
            var v = p;
            sizeMenu.Add(Item($"{v * 100:0}%", () => SetCharacterScale(v), Math.Abs(_window.CharacterScale - v) < 0.01));
        }
        sizeMenu.Add(new NativeMenuItemSeparator());
        sizeMenu.Add(new NativeMenuItem(L.T(OperatingSystem.IsMacOS() ? "menu.size.hint.mac" : "menu.size.hint")) { IsEnabled = false });
        menu.Add(new NativeMenuItem($"{L.T("menu.size")} ({_window.CharacterScale * 100:0}%)") { Menu = sizeMenu });
        menu.Add(Item(L.T("menu.guide"), ShowGuide));
        var langMenu = new NativeMenu();
        foreach (var (code, label) in LanguageChoices())
        {
            var c = code;
            langMenu.Add(Item(label, () => SetLanguage(c), string.Equals(_config.Language, c, StringComparison.OrdinalIgnoreCase)));
        }
        menu.Add(new NativeMenuItem(L.T("menu.language")) { Menu = langMenu });
        menu.Add(new NativeMenuItemSeparator());

        menu.Add(Item(L.T("menu.sound"), () => Toggle(v => _config.Sound = v, _config.Sound), _config.Sound));
        menu.Add(Item(L.T("menu.hideWhenIdle"), () => Toggle(v => _config.HideWhenIdle = v, _config.HideWhenIdle), _config.HideWhenIdle));
        if (Platform.AutostartSupported)
        {
            bool on = Platform.IsAutostart();
            menu.Add(Item(L.T(OperatingSystem.IsMacOS() ? "menu.autostart.mac" : "menu.autostart.win"),
                () => { Platform.SetAutostart(!on); UpdateTray(); }, on));
        }
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Item(L.T("menu.openConfigIn", Platform.FileManagerName), () => Platform.OpenFolder(AppConfig.Dir)));
        menu.Add(Item(L.T("menu.quit"), Quit));
        _tray.Menu = menu;
    }

    private void Quit() => _lifetime.Shutdown();

    public void Dispose()
    {
        _server?.Stop();
        _nagTimer.Stop();
        if (_tray != null) { _tray.IsVisible = false; _tray.Dispose(); }
    }
}

/// <summary>Draws the small paperclip icon for the tray / menu bar at run time.</summary>
internal static class TrayIconImage
{
    public static WindowIcon Create()
    {
        const int size = 64;
        var wire = Avalonia.Media.Geometry.Parse(
            "M 38,46 L 38,22 A 6,6 0 0 0 26,22 L 26,50 A 10,8 0 0 0 46,50 L 46,16 A 15,14 0 0 0 16,16 L 16,56");
        var dark = new Avalonia.Media.Pen(new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(60, 66, 78)), 7,
            lineCap: Avalonia.Media.PenLineCap.Round, lineJoin: Avalonia.Media.PenLineJoin.Round);
        var light = new Avalonia.Media.Pen(new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromRgb(214, 222, 232)), 3,
            lineCap: Avalonia.Media.PenLineCap.Round, lineJoin: Avalonia.Media.PenLineJoin.Round);
        var rtb = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
        using (var ctx = rtb.CreateDrawingContext())
        {
            ctx.DrawGeometry(null, dark, wire);
            ctx.DrawGeometry(null, light, wire);
        }
        var ms = new MemoryStream();
        rtb.Save(ms);
        ms.Position = 0;
        return new WindowIcon(ms);
    }
}
