using System.IO.Pipelines;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Se2DevBridge.Mcp.Tests;

/// <summary>Drives the real MCP server over in-memory streams, the way Claude Code drives it over stdio.</summary>
public sealed class McpServerTests : IAsyncDisposable
{
    private static readonly string[] ExpectedTools =
    [
        "se2_await", "se2_find_types", "se2_get", "se2_invoke", "se2_log_tail",
        "se2_members", "se2_new", "se2_ping", "se2_release", "se2_set",
    ];

    private readonly FakeBridge _bridge = new(FakeBridge.Echo);
    private readonly BridgeClient _bridgeClient;
    private readonly ServiceProvider _services;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _serverRun;
    private readonly Pipe _toServer = new();
    private readonly Pipe _toClient = new();

    public McpServerTests()
    {
        _bridgeClient = new BridgeClient(_bridge.Options(), TimeSpan.FromSeconds(5));
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(_bridgeClient);
        services.AddMcpServer(Program.ConfigureServer)
            .WithStreamServerTransport(_toServer.Reader.AsStream(), _toClient.Writer.AsStream())
            .WithTools<Se2Tools>();
        _services = services.BuildServiceProvider();
        _serverRun = _services.GetRequiredService<McpServer>().RunAsync(_stop.Token);
    }

    [Fact]
    public async Task Lists_one_tool_per_bridge_op_each_with_a_description_and_an_object_schema()
    {
        await using var client = await ConnectAsync();

        var tools = await client.ListToolsAsync();

        Assert.Equal(ExpectedTools, tools.Select(t => t.Name).Order());
        Assert.All(tools, tool =>
        {
            Assert.False(string.IsNullOrWhiteSpace(tool.Description));
            Assert.Equal("object", tool.JsonSchema.GetProperty("type").GetString());
        });
    }

    [Fact]
    public async Task Calling_a_tool_reaches_the_bridge_and_returns_json_text()
    {
        await using var client = await ConnectAsync();

        var result = await client.CallToolAsync("se2_find_types", new Dictionary<string, object?> { ["pattern"] = "Cube" });

        Assert.NotEqual(true, result.IsError);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Equal("Cube", JsonNode.Parse(text)?["echo"]?["pattern"]?.GetValue<string>());
    }

    [Fact]
    public async Task A_refused_call_comes_back_as_a_tool_error_with_the_reason()
    {
        await using var client = await ConnectAsync();

        var result = await client.CallToolAsync("se2_release", new Dictionary<string, object?>());

        Assert.True(result.IsError);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Contains("refs", text);
    }

    private Task<McpClient> ConnectAsync() =>
        McpClient.CreateAsync(new StreamClientTransport(_toServer.Writer.AsStream(), _toClient.Reader.AsStream()));

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        try
        {
            await _serverRun;
        }
        catch (OperationCanceledException)
        {
        }

        await _services.DisposeAsync();
        await _bridgeClient.DisposeAsync();
        await _bridge.DisposeAsync();
        _stop.Dispose();
    }
}
