using Daemonic.Systemd;

namespace Daemonic.Systemd.Tests;

/// <summary>Read-only checks against the real systemd instances on this machine.</summary>
public class SystemdManagerSmokeTests
{
    [Fact]
    public async Task ListServices_SystemBus_ContainsJournald()
    {
        await using SystemdManager manager = new(SystemdBus.System);

        IReadOnlyList<ServiceInfo> services = await manager.ListServicesAsync();

        ServiceInfo journald = Assert.Single(services, s => s.Name == "systemd-journald.service");
        Assert.Equal("active", journald.ActiveState);
    }

    [Fact]
    public async Task GetDetails_SystemBus_ReadsProperties()
    {
        await using SystemdManager manager = new(SystemdBus.System);

        ServiceDetails details = await manager.GetDetailsAsync("systemd-journald.service");

        Assert.Equal("systemd-journald.service", details.Info.Name);
        Assert.True(details.MainPid > 0);
        Assert.NotNull(details.FragmentPath);
        Assert.NotNull(details.ExecStart);
    }

    [Fact]
    public async Task ListServices_UserBus_Works()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS")))
        {
            return; // no user session available (e.g. CI)
        }

        await using SystemdManager manager = new(SystemdBus.User);
        IReadOnlyList<ServiceInfo> services = await manager.ListServicesAsync();
        Assert.All(services, s => Assert.Equal(SystemdBus.User, s.Bus));
    }

    [Fact]
    public async Task Journal_ReadsSomeEntries()
    {
        List<LogEntry> entries = [];
        await foreach (LogEntry entry in JournalReader.ReadAsync("systemd-journald.service", SystemdBus.System, lines: 5))
        {
            entries.Add(entry);
        }
        Assert.NotEmpty(entries);
    }
}
