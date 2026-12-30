namespace Se2DevBridge.Mcp.Tests;

public class BridgeOptionsTests
{
    [Fact]
    public void Defaults_to_localhost_8765()
    {
        var options = BridgeOptions.FromEnvironment(Env());

        Assert.Equal(new BridgeOptions("127.0.0.1", 8765), options);
        Assert.Equal("127.0.0.1:8765", options.Endpoint);
    }

    [Fact]
    public void Reads_host_and_port_from_the_environment()
    {
        var options = BridgeOptions.FromEnvironment(Env(("SE2DEVBRIDGE_HOST", "localhost"), ("SE2DEVBRIDGE_PORT", "9000")));

        Assert.Equal(new BridgeOptions("localhost", 9000), options);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("70000")]
    public void Refuses_an_invalid_port(string port)
    {
        Assert.Throws<BridgeConfigException>(() => BridgeOptions.FromEnvironment(Env(("SE2DEVBRIDGE_PORT", port))));
    }

    private static Func<string, string?> Env(params (string Name, string Value)[] variables) =>
        name => variables.FirstOrDefault(v => v.Name == name).Value;
}
