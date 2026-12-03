using System;
using System.IO;
using System.Threading.Tasks;
using FileLib;
using LoggerLib;

namespace Daemonic.App.Services;

/// <summary>
/// Thin wrapper around LoggerLib's static <see cref="Logger"/>: configures it once and offers
/// fire-and-forget methods that never throw into the UI.
/// </summary>
public static class AppLog
{
    /// <summary><c>~/.local/share/Daemonic/logs</c> (or <c>$XDG_DATA_HOME/Daemonic/logs</c>).</summary>
    public static string LogDirectory => Path.Combine(DirectoryHelper.GetAppDataDirPath(), "Daemonic", "logs");

    public static void Initialize()
    {
        Logger.LogDir = LogDirectory;
        Logger.KeepLogs = 30;
        Logger.LogLevel = LogLevel.Info;
#if DEBUG
        Logger.LogDebug = true;
#else
        Logger.LogDebug = false;
#endif
        // Cancelled journal streams and D-Bus calls throw and are caught on purpose; don't log those.
        Logger.LogFirstChance = false;
        Logger.LogToTerminal = true;
        Logger.AddHeaderInfo("App", "Daemonic");
        Logger.AddHeaderInfo("Version", AppInfo.Version);
        Logger.CreateFile();
    }

    public static void Debug(string message) => Write(LogLevel.Debug, message);

    public static void Info(string message) => Write(LogLevel.Info, message);

    public static void Warning(string message) => Write(LogLevel.Warning, message);

    public static void Error(string message) => Write(LogLevel.Error, message);

    public static void Error(string message, Exception exception) => Write(LogLevel.Error, $"{message}: {exception}");

    private static void Write(LogLevel level, string message)
    {
        if (!Logger.HasFileBeenCreated)
        {
            return;
        }

        Task task = Logger.Log(level, message);
        task.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
    }
}
