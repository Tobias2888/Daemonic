using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace Daemonic.Systemd;

/// <summary>
/// Reads journal entries for a unit by running <c>journalctl -o json</c>.
/// (systemd does not expose the journal over D-Bus.)
/// </summary>
public static class JournalReader
{
    /// <summary>
    /// Streams journal entries for <paramref name="unit"/>. With <paramref name="follow"/> the
    /// sequence never completes on its own; cancel <paramref name="ct"/> to stop it.
    /// </summary>
    public static async IAsyncEnumerable<LogEntry> ReadAsync(
        string unit,
        SystemdBus bus,
        int lines = 500,
        bool follow = false,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ProcessStartInfo psi = new("journalctl")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
        };
        if (bus == SystemdBus.User)
        {
            psi.ArgumentList.Add("--user");
        }
        psi.ArgumentList.Add("--unit=" + unit);
        psi.ArgumentList.Add("--output=json");
        psi.ArgumentList.Add("--no-pager");
        psi.ArgumentList.Add("--lines=" + lines);
        if (follow)
        {
            psi.ArgumentList.Add("--follow");
        }

        using Process process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start journalctl.");
        using CancellationTokenRegistration registration = ct.Register(() =>
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill();
                }
            }
            catch (InvalidOperationException)
            {
                // already exited
            }
        });

        Task<string> stderrTask = process.StandardError.ReadToEndAsync(CancellationToken.None);

        while (true)
        {
            string? line;
            try
            {
                line = await process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                yield break;
            }

            if (line is null)
            {
                break;
            }

            if (TryParse(line, out LogEntry? entry))
            {
                yield return entry;
            }
        }

        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        if (ct.IsCancellationRequested)
        {
            yield break;
        }

        string stderr = (await stderrTask.ConfigureAwait(false)).Trim();
        if (process.ExitCode != 0 && stderr.Length > 0)
        {
            throw new InvalidOperationException("journalctl failed: " + stderr);
        }
        if (stderr.Length > 0)
        {
            // e.g. "Hint: You are currently not seeing messages from other users and the system."
            yield return new LogEntry(DateTimeOffset.Now, 5, stderr, "journalctl", null);
        }
    }

    /// <summary>Parses one line of <c>journalctl -o json</c> output.</summary>
    public static bool TryParse(string jsonLine, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out LogEntry? entry)
    {
        entry = null;
        if (string.IsNullOrWhiteSpace(jsonLine))
        {
            return false;
        }

        try
        {
            using JsonDocument doc = JsonDocument.Parse(jsonLine);
            JsonElement root = doc.RootElement;

            DateTimeOffset timestamp = DateTimeOffset.MinValue;
            if (GetString(root, "__REALTIME_TIMESTAMP") is { } ts && long.TryParse(ts, out long usec))
            {
                timestamp = DateTimeOffset.FromUnixTimeMilliseconds(usec / 1000).ToLocalTime();
            }

            int priority = int.TryParse(GetString(root, "PRIORITY"), out int p) ? p : 6;
            int? pid = int.TryParse(GetString(root, "_PID"), out int parsedPid) ? parsedPid : null;
            string? identifier = GetString(root, "SYSLOG_IDENTIFIER") ?? GetString(root, "_COMM");
            string message = GetString(root, "MESSAGE") ?? string.Empty;

            entry = new LogEntry(timestamp, priority, message, identifier, pid);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// journalctl emits fields as strings, as byte arrays (non-UTF-8 / binary data),
    /// or as arrays of those when a field occurs more than once.
    /// </summary>
    private static string? GetString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out JsonElement value))
        {
            return null;
        }

        switch (value.ValueKind)
        {
            case JsonValueKind.String:
                return value.GetString();
            case JsonValueKind.Array when value.GetArrayLength() > 0:
                if (value[0].ValueKind == JsonValueKind.Number)
                {
                    byte[] bytes = new byte[value.GetArrayLength()];
                    int i = 0;
                    foreach (JsonElement b in value.EnumerateArray())
                    {
                        bytes[i++] = b.TryGetByte(out byte parsed) ? parsed : (byte)'?';
                    }
                    return Encoding.UTF8.GetString(bytes);
                }
                return value[0].ValueKind == JsonValueKind.String ? value[0].GetString() : null;
            default:
                return null;
        }
    }
}
