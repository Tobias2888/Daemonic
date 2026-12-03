using Daemonic.Systemd;

namespace Daemonic.Systemd.Tests;

public class UnitFileWriterTests
{
    private static NewServiceSpec Spec(string name = "demo", string exec = "/usr/bin/sleep infinity") => new()
    {
        Name = name,
        ExecStart = exec,
        Description = "Demo service",
    };

    [Fact]
    public void Build_SystemUnit_IncludesUserAndMultiUserTarget()
    {
        NewServiceSpec spec = Spec() with
        {
            User = "nobody",
            Restart = "on-failure",
            WorkingDirectory = "/tmp",
            Environment = [new KeyValuePair<string, string>("FOO", "a \"b\"")],
        };

        string text = UnitFileWriter.Build(spec, SystemdBus.System);

        Assert.Contains("Description=Demo service", text);
        Assert.Contains("ExecStart=/usr/bin/sleep infinity", text);
        Assert.Contains("User=nobody", text);
        Assert.Contains("Restart=on-failure", text);
        Assert.Contains("WorkingDirectory=/tmp", text);
        Assert.Contains("Environment=\"FOO=a \\\"b\\\"\"", text);
        Assert.Contains("WantedBy=multi-user.target", text);
    }

    [Fact]
    public void Build_UserUnit_OmitsUserAndUsesDefaultTarget()
    {
        string text = UnitFileWriter.Build(Spec() with { User = "root" }, SystemdBus.User);

        Assert.DoesNotContain("User=", text);
        Assert.DoesNotContain("Restart=", text);
        Assert.Contains("WantedBy=default.target", text);
    }

    [Theory]
    [InlineData("demo", "demo.service")]
    [InlineData(" demo.service ", "demo.service")]
    public void NormalizeName_AppendsSuffix(string input, string expected)
    {
        Assert.Equal(expected, UnitFileWriter.NormalizeName(input));
    }

    [Fact]
    public void Validate_AcceptsValidSpec()
    {
        Assert.Empty(UnitFileWriter.Validate(Spec()));
    }

    [Theory]
    [InlineData("", "/bin/true")]
    [InlineData("bad name", "/bin/true")]
    [InlineData("../evil", "/bin/true")]
    [InlineData("ok", "")]
    [InlineData("ok", "/bin/true\nExecStartPre=/bin/evil")]
    public void Validate_RejectsInvalidSpec(string name, string exec)
    {
        Assert.NotEmpty(UnitFileWriter.Validate(Spec(name, exec)));
    }

    [Fact]
    public void Validate_RejectsBadEnvironmentKey()
    {
        NewServiceSpec spec = Spec() with { Environment = [new KeyValuePair<string, string>("1BAD", "x")] };
        Assert.NotEmpty(UnitFileWriter.Validate(spec));
    }

    [Fact]
    public void GetUnitDirectory_ResolvesUserAndSystemPaths()
    {
        string? xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        string configHome = string.IsNullOrEmpty(xdg)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config")
            : xdg;

        Assert.Equal(Path.Combine(configHome, "systemd", "user"), UnitFileWriter.GetUnitDirectory(SystemdBus.User));
        Assert.Equal("/etc/systemd/system", UnitFileWriter.GetUnitDirectory(SystemdBus.System));
    }
}
