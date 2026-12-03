using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Daemonic.Systemd;

/// <summary>Input for creating a new service unit.</summary>
public sealed record NewServiceSpec
{
    public required string Name { get; init; }
    public string Description { get; init; } = string.Empty;
    public required string ExecStart { get; init; }
    public string? WorkingDirectory { get; init; }

    /// <summary>Only honoured for system services.</summary>
    public string? User { get; init; }

    /// <summary>simple, exec, forking, oneshot, notify, idle.</summary>
    public string Type { get; init; } = "simple";

    /// <summary>no, on-success, on-failure, on-abnormal, on-watchdog, on-abort, always.</summary>
    public string Restart { get; init; } = "no";

    public IReadOnlyList<KeyValuePair<string, string>> Environment { get; init; } = [];

    /// <summary>Target for [Install]; defaults to multi-user.target (system) or default.target (user).</summary>
    public string? WantedBy { get; init; }
}

/// <summary>Builds and installs unit files.</summary>
public static partial class UnitFileWriter
{
    [GeneratedRegex(@"^[A-Za-z0-9:_.\\-]+(@[A-Za-z0-9:_.\\-]*)?$")]
    private static partial Regex UnitNameRegex();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex EnvKeyRegex();

    /// <summary>Appends <c>.service</c> if missing.</summary>
    public static string NormalizeName(string name)
    {
        string trimmed = name.Trim();
        return trimmed.EndsWith(".service", StringComparison.Ordinal) ? trimmed : trimmed + ".service";
    }

    /// <summary>Returns a list of problems with the spec; empty if it is valid.</summary>
    public static IReadOnlyList<string> Validate(NewServiceSpec spec)
    {
        List<string> errors = [];
        string baseName = NormalizeName(spec.Name)[..^".service".Length];
        if (string.IsNullOrWhiteSpace(spec.Name))
        {
            errors.Add("Name is required.");
        }
        else if (!UnitNameRegex().IsMatch(baseName) || baseName.Contains('/'))
        {
            errors.Add("Name may only contain letters, digits and : _ . \\ -");
        }

        if (string.IsNullOrWhiteSpace(spec.ExecStart))
        {
            errors.Add("ExecStart is required.");
        }
        else if (spec.ExecStart.Contains('\n'))
        {
            errors.Add("ExecStart must be a single line.");
        }

        foreach (KeyValuePair<string, string> pair in spec.Environment)
        {
            if (!EnvKeyRegex().IsMatch(pair.Key))
            {
                errors.Add($"Invalid environment variable name '{pair.Key}'.");
            }
        }

        foreach (string? value in new[] { spec.Description, spec.WorkingDirectory, spec.User, spec.WantedBy })
        {
            if (value is not null && value.Contains('\n'))
            {
                errors.Add("Fields must not contain line breaks.");
                break;
            }
        }

        return errors;
    }

    /// <summary>Renders the unit file text.</summary>
    public static string Build(NewServiceSpec spec, SystemdBus bus)
    {
        StringBuilder sb = new();
        sb.AppendLine("[Unit]");
        if (!string.IsNullOrWhiteSpace(spec.Description))
        {
            sb.Append("Description=").AppendLine(spec.Description.Trim());
        }
        if (bus == SystemdBus.System)
        {
            sb.AppendLine("After=network.target");
        }

        sb.AppendLine();
        sb.AppendLine("[Service]");
        sb.Append("Type=").AppendLine(string.IsNullOrWhiteSpace(spec.Type) ? "simple" : spec.Type.Trim());
        sb.Append("ExecStart=").AppendLine(spec.ExecStart.Trim());
        if (!string.IsNullOrWhiteSpace(spec.WorkingDirectory))
        {
            sb.Append("WorkingDirectory=").AppendLine(spec.WorkingDirectory.Trim());
        }
        if (bus == SystemdBus.System && !string.IsNullOrWhiteSpace(spec.User))
        {
            sb.Append("User=").AppendLine(spec.User.Trim());
        }
        foreach (KeyValuePair<string, string> pair in spec.Environment)
        {
            string escaped = pair.Value.Replace("\\", "\\\\").Replace("\"", "\\\"");
            sb.Append("Environment=\"").Append(pair.Key).Append('=').Append(escaped).AppendLine("\"");
        }
        if (!string.IsNullOrWhiteSpace(spec.Restart) && spec.Restart != "no")
        {
            sb.Append("Restart=").AppendLine(spec.Restart.Trim());
        }

        sb.AppendLine();
        sb.AppendLine("[Install]");
        string wantedBy = string.IsNullOrWhiteSpace(spec.WantedBy)
            ? (bus == SystemdBus.System ? "multi-user.target" : "default.target")
            : spec.WantedBy.Trim();
        sb.Append("WantedBy=").AppendLine(wantedBy);
        return sb.ToString();
    }

    /// <summary>The directory new unit files are written to.</summary>
    public static string GetUnitDirectory(SystemdBus bus)
    {
        if (bus == SystemdBus.System)
        {
            return "/etc/systemd/system";
        }

        string? configHome = System.Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrEmpty(configHome))
        {
            configHome = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), ".config");
        }
        return Path.Combine(configHome, "systemd", "user");
    }

    /// <summary>
    /// Writes the unit file. User units are written directly; system units are copied into
    /// <c>/etc/systemd/system</c> with <c>pkexec install</c>, which asks polkit for authorization.
    /// Call <see cref="SystemdManager.ReloadAsync"/> afterwards.
    /// </summary>
    /// <returns>The full path of the written unit file.</returns>
    public static async Task<string> InstallAsync(NewServiceSpec spec, SystemdBus bus, CancellationToken ct = default)
    {
        IReadOnlyList<string> errors = Validate(spec);
        if (errors.Count > 0)
        {
            throw new ArgumentException(string.Join(System.Environment.NewLine, errors), nameof(spec));
        }

        string name = NormalizeName(spec.Name);
        string directory = GetUnitDirectory(bus);
        string target = Path.Combine(directory, name);
        if (File.Exists(target))
        {
            throw new InvalidOperationException($"{target} already exists.");
        }

        string content = Build(spec, bus);

        if (bus == SystemdBus.User)
        {
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(target, content, ct).ConfigureAwait(false);
            return target;
        }

        string temp = Path.Combine(Path.GetTempPath(), $"daemonic-{Guid.NewGuid():N}.service");
        try
        {
            await File.WriteAllTextAsync(temp, content, ct).ConfigureAwait(false);

            ProcessStartInfo psi = new("pkexec")
            {
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            psi.ArgumentList.Add("install");
            psi.ArgumentList.Add("-m");
            psi.ArgumentList.Add("0644");
            psi.ArgumentList.Add("-o");
            psi.ArgumentList.Add("root");
            psi.ArgumentList.Add("-g");
            psi.ArgumentList.Add("root");
            psi.ArgumentList.Add(temp);
            psi.ArgumentList.Add(target);

            using Process process = Process.Start(psi) ?? throw new InvalidOperationException("Could not start pkexec.");
            string stderr = await process.StandardError.ReadToEndAsync(ct).ConfigureAwait(false);
            await process.WaitForExitAsync(ct).ConfigureAwait(false);

            switch (process.ExitCode)
            {
                case 0:
                    return target;
                case 126:
                    throw new SystemdException("Authorization was cancelled.", "org.freedesktop.DBus.Error.AccessDenied");
                case 127:
                    throw new SystemdException("Not authorized to write " + target + ".", "org.freedesktop.DBus.Error.AccessDenied");
                default:
                    throw new InvalidOperationException($"Writing {target} failed: {stderr.Trim()}");
            }
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
