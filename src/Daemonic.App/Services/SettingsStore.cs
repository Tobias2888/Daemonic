using System;
using System.IO;
using System.Text.Json;

namespace Daemonic.App.Services;

/// <summary>User preferences.</summary>
public sealed class AppSettings
{
    /// <summary>Id of an <see cref="AccentPresets"/> entry, <c>system</c>, or <c>custom</c>.</summary>
    public string Accent { get; set; } = AccentPresets.SystemId;

    /// <summary>Hex colour (<c>#RRGGBB</c>) used when <see cref="Accent"/> is <c>custom</c>.</summary>
    public string CustomAccent { get; set; } = "#3B82F6";
}

/// <summary>Persists <see cref="AppSettings"/> in <c>~/.config/Daemonic/settings.json</c>.</summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly string _path;

    public SettingsStore(string? path = null)
    {
        _path = path ?? Path.Combine(AppPaths.ConfigDirectory, "settings.json");
        Settings = Load(_path);
    }

    public AppSettings Settings { get; }

    public void Save() => AppPaths.WriteAtomically(_path, JsonSerializer.Serialize(Settings, JsonOptions));

    private static AppSettings Load(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOptions) ?? new AppSettings();
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // Fall back to defaults if the file is unreadable.
        }
        return new AppSettings();
    }
}
