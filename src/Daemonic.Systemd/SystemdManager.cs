using Tmds.DBus.Protocol;

namespace Daemonic.Systemd;

/// <summary>
/// Talks to a systemd manager (system or user instance) over D-Bus.
/// Privileged calls are sent with the "allow interactive authorization" flag,
/// so polkit can prompt the user for credentials.
/// </summary>
public sealed class SystemdManager : IAsyncDisposable
{
    private const string Destination = "org.freedesktop.systemd1";
    private const string ManagerPath = "/org/freedesktop/systemd1";
    private const string ManagerInterface = "org.freedesktop.systemd1.Manager";
    private const string UnitInterface = "org.freedesktop.systemd1.Unit";
    private const string ServiceInterface = "org.freedesktop.systemd1.Service";
    private const string PropertiesInterface = "org.freedesktop.DBus.Properties";

    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private readonly List<IDisposable> _subscriptions = [];
    private DBusConnection? _connection;

    public SystemdManager(SystemdBus bus)
    {
        Bus = bus;
    }

    public SystemdBus Bus { get; }

    /// <summary>A unit's state or properties changed. Raised on a thread-pool thread.</summary>
    public event EventHandler<UnitChangedEventArgs>? UnitChanged;

    /// <summary>Unit files were added, removed, enabled or disabled. Raised on a thread-pool thread.</summary>
    public event EventHandler? UnitFilesChanged;

    // ----------------------------------------------------------------- listing

    public async Task<IReadOnlyList<ServiceInfo>> ListServicesAsync(CancellationToken ct = default)
    {
        DBusConnection connection = await GetConnectionAsync().ConfigureAwait(false);

        // Loaded units (running, failed, or otherwise referenced).
        List<UnitRow> loaded = await CallAsync(connection,
            CreateManagerCall(connection, "ListUnitsByPatterns", "asas", (ref MessageWriter w) =>
            {
                w.WriteArray(Array.Empty<string>());
                w.WriteArray(new[] { "*.service" });
            }),
            static (Message m, object? _) => ReadUnitList(m)).ConfigureAwait(false);

        // Installed unit files (includes disabled / not-loaded units).
        Dictionary<string, string> files = await CallAsync(connection,
            CreateManagerCall(connection, "ListUnitFilesByPatterns", "asas", (ref MessageWriter w) =>
            {
                w.WriteArray(Array.Empty<string>());
                w.WriteArray(new[] { "*.service" });
            }),
            static (Message m, object? _) => ReadUnitFileList(m)).ConfigureAwait(false);

        ct.ThrowIfCancellationRequested();

        Dictionary<string, ServiceInfo> result = new(StringComparer.Ordinal);
        foreach (UnitRow u in loaded)
        {
            files.TryGetValue(u.Name, out string? fileState);
            result[u.Name] = new ServiceInfo(u.Name, u.Description, u.LoadState, u.ActiveState, u.SubState,
                fileState ?? string.Empty, Bus);
        }

        foreach (KeyValuePair<string, string> file in files)
        {
            // Template units (foo@.service) cannot be started directly; skip them in the list.
            if (result.ContainsKey(file.Key) || file.Key.EndsWith("@.service", StringComparison.Ordinal))
            {
                continue;
            }
            result[file.Key] = new ServiceInfo(file.Key, string.Empty, "not-loaded", "inactive", "dead", file.Value, Bus);
        }

        return result.Values.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Reads the current state of a single service.</summary>
    public async Task<ServiceInfo> GetServiceAsync(string name, CancellationToken ct = default)
    {
        Dictionary<string, VariantValue> unit = await GetAllPropertiesAsync(name, UnitInterface).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return ToServiceInfo(name, unit);
    }

    public async Task<ServiceDetails> GetDetailsAsync(string name, CancellationToken ct = default)
    {
        Dictionary<string, VariantValue> unit = await GetAllPropertiesAsync(name, UnitInterface).ConfigureAwait(false);
        Dictionary<string, VariantValue> service;
        try
        {
            service = await GetAllPropertiesAsync(name, ServiceInterface).ConfigureAwait(false);
        }
        catch (SystemdException)
        {
            service = new Dictionary<string, VariantValue>();
        }
        ct.ThrowIfCancellationRequested();

        return new ServiceDetails(
            ToServiceInfo(name, unit),
            MainPid: GetUInt32(service, "MainPID") ?? 0,
            FragmentPath: NullIfEmpty(GetString(unit, "FragmentPath")),
            ExecStart: FormatExecStart(service),
            MemoryBytes: ValidCounter(GetUInt64(service, "MemoryCurrent")),
            TasksCurrent: ValidCounter(GetUInt64(service, "TasksCurrent")),
            ActiveEnterTimestamp: FromUsec(GetUInt64(unit, "ActiveEnterTimestamp")),
            InactiveEnterTimestamp: FromUsec(GetUInt64(unit, "InactiveEnterTimestamp")),
            Result: NullIfEmpty(GetString(service, "Result")));
    }

    // ----------------------------------------------------------------- actions

    public Task StartAsync(string name) => UnitJobAsync("StartUnit", name);

    public Task StopAsync(string name) => UnitJobAsync("StopUnit", name);

    public Task RestartAsync(string name) => UnitJobAsync("RestartUnit", name);

    public async Task EnableAsync(string name)
    {
        DBusConnection connection = await GetConnectionAsync().ConfigureAwait(false);
        await CallAsync(connection, CreateManagerCall(connection, "EnableUnitFiles", "asbb", (ref MessageWriter w) =>
        {
            w.WriteArray(new[] { name });
            w.WriteBool(false); // runtime
            w.WriteBool(false); // force
        }, interactive: true)).ConfigureAwait(false);
        await ReloadAsync().ConfigureAwait(false);
    }

    public async Task DisableAsync(string name)
    {
        DBusConnection connection = await GetConnectionAsync().ConfigureAwait(false);
        await CallAsync(connection, CreateManagerCall(connection, "DisableUnitFiles", "asb", (ref MessageWriter w) =>
        {
            w.WriteArray(new[] { name });
            w.WriteBool(false); // runtime
        }, interactive: true)).ConfigureAwait(false);
        await ReloadAsync().ConfigureAwait(false);
    }

    /// <summary>Equivalent of <c>systemctl daemon-reload</c>.</summary>
    public async Task ReloadAsync()
    {
        DBusConnection connection = await GetConnectionAsync().ConfigureAwait(false);
        await CallAsync(connection, CreateManagerCall(connection, "Reload", null, null, interactive: true))
            .ConfigureAwait(false);
    }

    private async Task UnitJobAsync(string method, string name)
    {
        DBusConnection connection = await GetConnectionAsync().ConfigureAwait(false);
        await CallAsync(connection, CreateManagerCall(connection, method, "ss", (ref MessageWriter w) =>
        {
            w.WriteString(name);
            w.WriteString("replace");
        }, interactive: true)).ConfigureAwait(false);
    }

    // ----------------------------------------------------------------- connection & signals

    private async Task<DBusConnection> GetConnectionAsync()
    {
        if (_connection is { } existing)
        {
            return existing;
        }

        await _connectLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_connection is { } current)
            {
                return current;
            }

            string? address = Bus == SystemdBus.System ? DBusAddress.System : DBusAddress.Session;
            if (string.IsNullOrEmpty(address))
            {
                throw new SystemdException(
                    Bus == SystemdBus.System
                        ? "System bus address is unknown."
                        : "Session bus address is unknown (DBUS_SESSION_BUS_ADDRESS not set).",
                    null);
            }

            DBusConnection connection = new(address);
            try
            {
                await connection.ConnectAsync().ConfigureAwait(false);
                await SubscribeAsync(connection).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                connection.Dispose();
                throw new SystemdException(
                    $"Could not connect to the {Bus.ToString().ToLowerInvariant()} bus: {ex.Message}", null, ex);
            }

            _connection = connection;
            return connection;
        }
        finally
        {
            _connectLock.Release();
        }
    }

    private async Task SubscribeAsync(DBusConnection connection)
    {
        // Ask systemd to emit signals (JobRemoved, PropertiesChanged, ...).
        await CallAsync(connection, CreateManagerCall(connection, "Subscribe", null, null)).ConfigureAwait(false);

        MatchRule propertiesChanged = new()
        {
            Type = MessageType.Signal,
            Interface = PropertiesInterface,
            Member = "PropertiesChanged",
            PathNamespace = UnitPath.Prefix,
        };
        _subscriptions.Add(await connection.AddMatchAsync(
            propertiesChanged,
            static (Message m, object? _) =>
            {
                Reader reader = m.GetBodyReader();
                string iface = reader.ReadString();
                return iface == UnitInterface ? UnitPath.Decode(m.PathAsString ?? string.Empty) : null;
            },
            (Notification<string?> n) => RaiseUnitChanged(n),
            emitOnCapturedContext: false, ObserverFlags.None, null).ConfigureAwait(false));

        MatchRule jobRemoved = new()
        {
            Type = MessageType.Signal,
            Interface = ManagerInterface,
            Member = "JobRemoved",
            Path = ManagerPath,
        };
        _subscriptions.Add(await connection.AddMatchAsync(
            jobRemoved,
            static (Message m, object? _) =>
            {
                Reader reader = m.GetBodyReader();
                reader.ReadUInt32();     // job id
                reader.ReadObjectPath(); // job path
                return (string?)reader.ReadString();
            },
            (Notification<string?> n) => RaiseUnitChanged(n),
            emitOnCapturedContext: false, ObserverFlags.None, null).ConfigureAwait(false));

        MatchRule unitFilesChanged = new()
        {
            Type = MessageType.Signal,
            Interface = ManagerInterface,
            Member = "UnitFilesChanged",
            Path = ManagerPath,
        };
        _subscriptions.Add(await connection.AddMatchAsync(
            unitFilesChanged,
            static (Message _, object? _) => true,
            (Notification<bool> n) =>
            {
                if (n.HasValue)
                {
                    UnitFilesChanged?.Invoke(this, EventArgs.Empty);
                }
            },
            emitOnCapturedContext: false, ObserverFlags.None, null).ConfigureAwait(false));
    }

    private void RaiseUnitChanged(Notification<string?> notification)
    {
        if (notification.HasValue && notification.Value is { Length: > 0 } unit
            && unit.EndsWith(".service", StringComparison.Ordinal))
        {
            UnitChanged?.Invoke(this, new UnitChangedEventArgs(unit));
        }
    }

    public ValueTask DisposeAsync()
    {
        foreach (IDisposable subscription in _subscriptions)
        {
            subscription.Dispose();
        }
        _subscriptions.Clear();
        _connection?.Dispose();
        _connection = null;
        return ValueTask.CompletedTask;
    }

    // ----------------------------------------------------------------- helpers

    private delegate void BodyWriter(ref MessageWriter writer);

    private static MessageBuffer CreateManagerCall(DBusConnection connection, string method, string? signature,
        BodyWriter? body, bool interactive = false)
        => CreateCall(connection, ManagerPath, ManagerInterface, method, signature, body, interactive);

    private static MessageBuffer CreateCall(DBusConnection connection, string path, string iface, string method,
        string? signature, BodyWriter? body, bool interactive = false)
    {
        MessageWriter writer = connection.GetMessageWriter();
        try
        {
            writer.WriteMethodCallHeader(
                destination: Destination,
                path: path,
                @interface: iface,
                member: method,
                signature: signature,
                flags: interactive ? MessageFlags.AllowInteractiveAuthorization : MessageFlags.None);
            body?.Invoke(ref writer);
            return writer.CreateMessage();
        }
        finally
        {
            writer.Dispose();
        }
    }

    private static async Task CallAsync(DBusConnection connection, MessageBuffer message)
    {
        try
        {
            await connection.CallMethodAsync(message).ConfigureAwait(false);
        }
        catch (DBusErrorReplyException ex)
        {
            throw Translate(ex);
        }
    }

    private static async Task<T> CallAsync<T>(DBusConnection connection, MessageBuffer message,
        MessageValueReader<T> reader)
    {
        try
        {
            return await connection.CallMethodAsync(message, reader, null).ConfigureAwait(false);
        }
        catch (DBusErrorReplyException ex)
        {
            throw Translate(ex);
        }
    }

    private async Task<Dictionary<string, VariantValue>> GetAllPropertiesAsync(string unitName, string iface)
    {
        DBusConnection connection = await GetConnectionAsync().ConfigureAwait(false);
        return await CallAsync(connection,
            CreateCall(connection, UnitPath.Encode(unitName), PropertiesInterface, "GetAll", "s",
                (ref MessageWriter w) => w.WriteString(iface)),
            static (Message m, object? _) => m.GetBodyReader().ReadDictionaryOfStringToVariantValue())
            .ConfigureAwait(false);
    }

    private static SystemdException Translate(DBusErrorReplyException ex)
    {
        string message = ex.ErrorName switch
        {
            "org.freedesktop.DBus.Error.AccessDenied" or "org.freedesktop.DBus.Error.InteractiveAuthorizationRequired"
                => "Not authorized: " + ex.ErrorMessage,
            _ => ex.ErrorMessage,
        };
        return new SystemdException(message, ex.ErrorName, ex);
    }

    private sealed record UnitRow(string Name, string Description, string LoadState, string ActiveState, string SubState);

    private static List<UnitRow> ReadUnitList(Message message)
    {
        // a(ssssssouso)
        Reader reader = message.GetBodyReader();
        List<UnitRow> list = [];
        ArrayEnd end = reader.ReadArrayStart(DBusType.Struct);
        while (reader.HasNext(end))
        {
            reader.AlignStruct();
            string name = reader.ReadString();
            string description = reader.ReadString();
            string loadState = reader.ReadString();
            string activeState = reader.ReadString();
            string subState = reader.ReadString();
            reader.ReadString();      // following
            reader.ReadObjectPath();  // unit path
            reader.ReadUInt32();      // job id
            reader.ReadString();      // job type
            reader.ReadObjectPath();  // job path
            list.Add(new UnitRow(name, description, loadState, activeState, subState));
        }
        return list;
    }

    private static Dictionary<string, string> ReadUnitFileList(Message message)
    {
        // a(ss): path, state
        Reader reader = message.GetBodyReader();
        Dictionary<string, string> dict = new(StringComparer.Ordinal);
        ArrayEnd end = reader.ReadArrayStart(DBusType.Struct);
        while (reader.HasNext(end))
        {
            reader.AlignStruct();
            string path = reader.ReadString();
            string state = reader.ReadString();
            // First match wins, like systemd's own search-path precedence (/etc before /usr/lib).
            dict.TryAdd(Path.GetFileName(path), state);
        }
        return dict;
    }

    private ServiceInfo ToServiceInfo(string name, Dictionary<string, VariantValue> unit) => new(
        GetString(unit, "Id") ?? name,
        GetString(unit, "Description") ?? string.Empty,
        GetString(unit, "LoadState") ?? string.Empty,
        GetString(unit, "ActiveState") ?? string.Empty,
        GetString(unit, "SubState") ?? string.Empty,
        GetString(unit, "UnitFileState") ?? string.Empty,
        Bus);

    private static string? GetString(Dictionary<string, VariantValue> d, string key)
        => d.TryGetValue(key, out VariantValue v) && v.Type == VariantValueType.String ? v.GetString() : null;

    private static uint? GetUInt32(Dictionary<string, VariantValue> d, string key)
        => d.TryGetValue(key, out VariantValue v) && v.Type == VariantValueType.UInt32 ? v.GetUInt32() : null;

    private static ulong? GetUInt64(Dictionary<string, VariantValue> d, string key)
        => d.TryGetValue(key, out VariantValue v) && v.Type == VariantValueType.UInt64 ? v.GetUInt64() : null;

    private static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

    /// <summary>systemd reports "unknown" counters as UINT64_MAX.</summary>
    private static ulong? ValidCounter(ulong? value) => value is null or ulong.MaxValue ? null : value;

    private static DateTimeOffset? FromUsec(ulong? usec)
        => usec is null or 0 ? null : DateTimeOffset.FromUnixTimeMilliseconds((long)(usec.Value / 1000)).ToLocalTime();

    private static string? FormatExecStart(Dictionary<string, VariantValue> service)
    {
        // ExecStart: a(sasbttttuii) -> path, argv, ignore_errors, ...
        if (!service.TryGetValue("ExecStart", out VariantValue v) || v.Type != VariantValueType.Array || v.Count == 0)
        {
            return null;
        }

        List<string> lines = [];
        for (int i = 0; i < v.Count; i++)
        {
            VariantValue entry = v.GetItem(i);
            if (entry.Type != VariantValueType.Struct || entry.Count < 2)
            {
                continue;
            }
            VariantValue argv = entry.GetItem(1);
            if (argv.Type == VariantValueType.Array && argv.Count > 0)
            {
                lines.Add(string.Join(' ', argv.GetArray<string>()));
            }
            else
            {
                lines.Add(entry.GetItem(0).GetString());
            }
        }
        return lines.Count == 0 ? null : string.Join(Environment.NewLine, lines);
    }
}
