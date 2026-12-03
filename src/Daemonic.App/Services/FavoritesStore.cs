using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Daemonic.Systemd;

namespace Daemonic.App.Services;

/// <summary>Persists favorite services per bus in <c>~/.config/Daemonic/favorites.json</c>.</summary>
public sealed class FavoritesStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly string _path;
    private readonly Dictionary<SystemdBus, HashSet<string>> _favorites;

    public FavoritesStore(string? path = null)
    {
        _path = path ?? DefaultPath;
        _favorites = Load(_path);
    }

    public static string DefaultPath
    {
        get
        {
            string? configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (string.IsNullOrEmpty(configHome))
            {
                configHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            }
            return Path.Combine(configHome, "Daemonic", "favorites.json");
        }
    }

    public bool IsFavorite(SystemdBus bus, string name) => _favorites[bus].Contains(name);

    /// <summary>Adds or removes a favorite and saves immediately.</summary>
    public void Set(SystemdBus bus, string name, bool isFavorite)
    {
        bool changed = isFavorite ? _favorites[bus].Add(name) : _favorites[bus].Remove(name);
        if (changed)
        {
            Save();
        }
    }

    private void Save()
    {
        FavoritesFile file = new()
        {
            System = _favorites[SystemdBus.System].Order(StringComparer.Ordinal).ToList(),
            User = _favorites[SystemdBus.User].Order(StringComparer.Ordinal).ToList(),
        };

        string? directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(file, JsonOptions));
        File.Move(temp, _path, overwrite: true);
    }

    private static Dictionary<SystemdBus, HashSet<string>> Load(string path)
    {
        FavoritesFile? file = null;
        try
        {
            if (File.Exists(path))
            {
                file = JsonSerializer.Deserialize<FavoritesFile>(File.ReadAllText(path), JsonOptions);
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // A broken favorites file should not prevent the app from starting.
        }

        return new Dictionary<SystemdBus, HashSet<string>>
        {
            [SystemdBus.System] = new HashSet<string>(file?.System ?? [], StringComparer.Ordinal),
            [SystemdBus.User] = new HashSet<string>(file?.User ?? [], StringComparer.Ordinal),
        };
    }

    private sealed class FavoritesFile
    {
        public List<string> System { get; set; } = [];
        public List<string> User { get; set; } = [];
    }
}
