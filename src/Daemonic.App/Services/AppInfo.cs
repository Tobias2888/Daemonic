using System.Reflection;

namespace Daemonic.App.Services;

public static class AppInfo
{
    /// <summary>
    /// The app version from the project's <c>&lt;Version&gt;</c>, e.g. <c>1.0.0</c> or <c>1.1.0-beta</c>
    /// (without the <c>+commit</c> suffix the SDK appends).
    /// </summary>
    public static string Version { get; } = ReadVersion();

    private static string ReadVersion()
    {
        Assembly assembly = typeof(AppInfo).Assembly;
        string? informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrEmpty(informational))
        {
            int plus = informational.IndexOf('+');
            return plus >= 0 ? informational[..plus] : informational;
        }
        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}
