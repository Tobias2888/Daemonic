using System;
using System.IO;

namespace Daemonic.App.Services;

public static class AppPaths
{
    /// <summary><c>$XDG_CONFIG_HOME/Daemonic</c>, defaulting to <c>~/.config/Daemonic</c>.</summary>
    public static string ConfigDirectory
    {
        get
        {
            string? configHome = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
            if (string.IsNullOrEmpty(configHome))
            {
                configHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            }
            return Path.Combine(configHome, "Daemonic");
        }
    }

    /// <summary>Writes a file via a temp file so a crash never leaves it half-written.</summary>
    public static void WriteAtomically(string path, string content)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string temp = path + ".tmp";
        File.WriteAllText(temp, content);
        File.Move(temp, path, overwrite: true);
    }
}
