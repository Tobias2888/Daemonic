using Daemonic.Systemd;

namespace Daemonic.Systemd.Tests;

public class UnitPathTests
{
    [Theory]
    [InlineData("sshd.service", "/org/freedesktop/systemd1/unit/sshd_2eservice")]
    [InlineData("systemd-journald.service", "/org/freedesktop/systemd1/unit/systemd_2djournald_2eservice")]
    [InlineData("getty@tty1.service", "/org/freedesktop/systemd1/unit/getty_40tty1_2eservice")]
    [InlineData("1password.service", "/org/freedesktop/systemd1/unit/_31password_2eservice")]
    public void Encode_MatchesSystemd(string name, string expected)
    {
        Assert.Equal(expected, UnitPath.Encode(name));
    }

    [Theory]
    [InlineData("sshd.service")]
    [InlineData("getty@tty1.service")]
    [InlineData("1password.service")]
    [InlineData("weird_name-x.service")]
    public void Decode_RoundTrips(string name)
    {
        Assert.Equal(name, UnitPath.Decode(UnitPath.Encode(name)));
    }

    [Fact]
    public void Decode_ForeignPath_ReturnsNull()
    {
        Assert.Null(UnitPath.Decode("/org/freedesktop/systemd1/job/42"));
    }
}
