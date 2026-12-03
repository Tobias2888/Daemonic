namespace Daemonic.Systemd;

/// <summary>Which systemd instance to talk to.</summary>
public enum SystemdBus
{
    /// <summary>The system manager (PID 1) on the system bus.</summary>
    System,

    /// <summary>The per-user manager on the session bus (<c>systemctl --user</c>).</summary>
    User,
}

/// <summary>Summary of a service unit as shown in lists.</summary>
public sealed record ServiceInfo(
    string Name,
    string Description,
    string LoadState,
    string ActiveState,
    string SubState,
    string UnitFileState,
    SystemdBus Bus);

/// <summary>Extended runtime information about a single service.</summary>
public sealed record ServiceDetails(
    ServiceInfo Info,
    uint MainPid,
    string? FragmentPath,
    string? ExecStart,
    ulong? MemoryBytes,
    ulong? TasksCurrent,
    DateTimeOffset? ActiveEnterTimestamp,
    DateTimeOffset? InactiveEnterTimestamp,
    string? Result);

/// <summary>A single journal entry.</summary>
public sealed record LogEntry(
    DateTimeOffset Timestamp,
    int Priority,
    string Message,
    string? Identifier,
    int? Pid);

/// <summary>Raised when systemd reports that a unit changed state.</summary>
public sealed class UnitChangedEventArgs(string unitName) : EventArgs
{
    public string UnitName { get; } = unitName;
}

/// <summary>A systemd D-Bus method returned an error.</summary>
public sealed class SystemdException(string message, string? dbusErrorName, Exception? inner = null)
    : Exception(message, inner)
{
    /// <summary>The D-Bus error name, e.g. <c>org.freedesktop.DBus.Error.AccessDenied</c>.</summary>
    public string? DBusErrorName { get; } = dbusErrorName;

    /// <summary>True when the failure was caused by missing authorization (polkit denied or cancelled).</summary>
    public bool IsAccessDenied =>
        DBusErrorName is "org.freedesktop.DBus.Error.AccessDenied"
            or "org.freedesktop.DBus.Error.InteractiveAuthorizationRequired";
}
