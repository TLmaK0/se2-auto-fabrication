namespace Se2DevBridge.Mcp.Tests;

public class ServerSettingsTests
{
    [Fact]
    public void Defaults_to_stdio_with_http_port_8766()
    {
        var settings = ServerSettings.Parse([], Env());

        Assert.Equal(new ServerSettings(McpTransport.Stdio, 8766), settings);
    }

    [Fact]
    public void The_environment_selects_http_and_its_port()
    {
        var settings = ServerSettings.Parse([], Env(("SE2DEVBRIDGE_MCP_TRANSPORT", "http"), ("SE2DEVBRIDGE_MCP_PORT", "9100")));

        Assert.Equal(new ServerSettings(McpTransport.Http, 9100), settings);
    }

    [Theory]
    [InlineData("--transport", "http", "--http-port", "9200")]
    [InlineData("--transport=HTTP", "--http-port=9200")]
    public void Arguments_select_the_transport_and_override_the_environment(params string[] args)
    {
        var settings = ServerSettings.Parse(args, Env(("SE2DEVBRIDGE_MCP_TRANSPORT", "stdio"), ("SE2DEVBRIDGE_MCP_PORT", "9100")));

        Assert.Equal(new ServerSettings(McpTransport.Http, 9200), settings);
    }

    [Theory]
    [InlineData("--transport", "sse")]
    [InlineData("--transport")]
    [InlineData("--http-port", "0")]
    [InlineData("--http-port", "x")]
    [InlineData("--verbose")]
    public void Refuses_bad_arguments(params string[] args)
    {
        Assert.Throws<BridgeConfigException>(() => ServerSettings.Parse(args, Env()));
    }

    [Fact]
    public void Refuses_an_unknown_transport_in_the_environment()
    {
        Assert.Throws<BridgeConfigException>(() => ServerSettings.Parse([], Env(("SE2DEVBRIDGE_MCP_TRANSPORT", "tcp"))));
    }

    private static Func<string, string?> Env(params (string Name, string Value)[] variables) =>
        name => variables.FirstOrDefault(v => v.Name == name).Value;
}
