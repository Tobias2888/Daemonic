using System.IO;
using FileLib;

namespace Daemonic.App.Services;

public static class AppPaths
{
    /// <summary>
    /// The app's config folder: <c>$XDG_CONFIG_HOME/Daemonic</c>, defaulting to <c>~/.config/Daemonic</c>.
    /// Resolved by FileLib, which also returns the invoking user's folder when run via sudo.
    /// </summary>
    public static string ConfigDirectory => Path.Combine(DirectoryHelper.GetAppConfigDirPath(), "Daemonic");

    /// <summary>Writes a file via a temp file so a crash never leaves it half-written.</summary>
    public static void WriteAtomically(string path, string content)
    {
        string? directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
        {
            DirectoryHelper.CreateDir(directory);
        }

        string temp = path + ".tmp";
        File.WriteAllText(temp, content);
        File.Move(temp, path, overwrite: true);
    }
}
