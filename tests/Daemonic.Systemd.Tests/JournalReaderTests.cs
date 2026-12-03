using Daemonic.Systemd;

namespace Daemonic.Systemd.Tests;

public class JournalReaderTests
{
    [Fact]
    public void TryParse_ReadsCommonFields()
    {
        const string line = """{"__REALTIME_TIMESTAMP":"1700000000123456","PRIORITY":"3","MESSAGE":"boom","_PID":"42","SYSLOG_IDENTIFIER":"demo"}""";

        bool ok = JournalReader.TryParse(line, out LogEntry? entry);

        Assert.True(ok);
        Assert.NotNull(entry);
        Assert.Equal(3, entry.Priority);
        Assert.Equal("boom", entry.Message);
        Assert.Equal(42, entry.Pid);
        Assert.Equal("demo", entry.Identifier);
        Assert.Equal(1700000000123L, entry.Timestamp.ToUnixTimeMilliseconds());
    }

    [Fact]
    public void TryParse_DecodesByteArrayMessage()
    {
        const string line = """{"MESSAGE":[104,105],"PRIORITY":"6"}""";

        Assert.True(JournalReader.TryParse(line, out LogEntry? entry));
        Assert.Equal("hi", entry!.Message);
    }

    [Fact]
    public void TryParse_DefaultsPriorityToInfo()
    {
        Assert.True(JournalReader.TryParse("""{"MESSAGE":"x"}""", out LogEntry? entry));
        Assert.Equal(6, entry!.Priority);
        Assert.Null(entry.Pid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    public void TryParse_RejectsGarbage(string line)
    {
        Assert.False(JournalReader.TryParse(line, out _));
    }
}
