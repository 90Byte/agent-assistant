using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AgentAssistant;

/// <summary>User settings, stored in config.json in the settings folder (Windows: %APPDATA%\AgentAssistant, macOS: ~/Library/Application Support/AgentAssistant).</summary>
public sealed class AppConfig
{
    public int Port { get; set; } = 47823;

    /// <summary>UI language: "auto" (system language), "en", "ko" or a code added in the lang folder.</summary>
    public string Language { get; set; } = "auto";

    /// <summary>"clipper" (built in) or the name of a character in a characters folder.</summary>
    public string Character { get; set; } = "clipper";

    public bool Sound { get; set; } = true;

    /// <summary>Path of a .wav file for the notification sound (system sound when empty).</summary>
    public string? SoundFile { get; set; }

    /// <summary>While a notification is unread, nag again every this many seconds. 0 turns it off.</summary>
    public int NagIntervalSeconds { get; set; } = 45;

    /// <summary>Whether nagging also plays the sound.</summary>
    public bool NagSound { get; set; } = false;

    /// <summary>Whether to hide the character when there is nothing to show.</summary>
    public bool HideWhenIdle { get; set; } = false;

    /// <summary>Default scale for the built-in Clipper and PNG packs when no per-character scale is set.</summary>
    public double Scale { get; set; } = 1.0;

    /// <summary>Default scale for .acs characters (their frames are small, around 124x93).</summary>
    public double AcsScale { get; set; } = 1.5;

    /// <summary>Character name -> scale. Set from the menu or with Ctrl/Cmd + wheel.</summary>
    public System.Collections.Generic.Dictionary<string, double> CharacterScales
    {
        get => _characterScales;
        // Keep names case-insensitive after JSON deserialization too.
        set => _characterScales = new(value ?? new(), StringComparer.OrdinalIgnoreCase);
    }
    private System.Collections.Generic.Dictionary<string, double> _characterScales = new(StringComparer.OrdinalIgnoreCase);

    public const double MinScale = 0.5, MaxScale = 4.0;

    public double ScaleFor(string character, bool isAcs)
    {
        if (CharacterScales.TryGetValue(character, out var s) && s > 0) return Math.Clamp(s, MinScale, MaxScale);
        return Math.Clamp(isAcs ? AcsScale : Scale, MinScale, MaxScale);
    }

    /// <summary>Whether .acs characters play their own sounds (only while sound is on).</summary>
    public bool CharacterSounds { get; set; } = true;

    /// <summary>Reverses the image stacking order of .acs frames (if a character looks wrong).</summary>
    public bool AcsReverseLayers { get; set; } = false;

    /// <summary>Whether the first-run character guide has been shown.</summary>
    public bool GuideShown { get; set; } = false;

    /// <summary>Bottom-right corner of the character window (screen pixels). Null = bottom right of the work area.</summary>
    public double? AnchorRight { get; set; }
    public double? AnchorBottom { get; set; }

    [JsonIgnore]
    public static string Dir => OperatingSystem.IsMacOS()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "Library", "Application Support", "AgentAssistant")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AgentAssistant");

    [JsonIgnore]
    public static string FilePath => Path.Combine(Dir, "config.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static AppConfig Load()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            Directory.CreateDirectory(Path.Combine(Dir, "characters"));
            if (File.Exists(FilePath))
            {
                var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(FilePath), JsonOpts);
                if (cfg != null) return cfg;
            }
        }
        catch
        {
            // A broken settings file falls back to the defaults.
        }
        var def = new AppConfig();
        def.Save();
        return def;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, JsonOpts));
        }
        catch
        {
        }
    }
}
