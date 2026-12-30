using System.Net;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Se2DevBridge.Mcp.Tests;

/// <summary>Runs the real Streamable HTTP host on a free loopback port, against the fake bridge.</summary>
public sealed class HttpTransportTests : IAsyncLifetime
{
    private readonly FakeBridge _bridge = new(FakeBridge.Echo);
    private WebApplication? _app;
    private Uri _baseAddress = null!;

    public async Task InitializeAsync()
    {
        _app = Program.BuildHttpServer(_bridge.Options(), port: 0);
        await _app.StartAsync();
        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        _baseAddress = new Uri(address);
    }

    [Fact]
    public void Listens_on_loopback_only()
    {
        Assert.Equal("127.0.0.1", _baseAddress.Host);
    }

    [Fact]
    public async Task Serves_the_tools_at_the_mcp_path_and_reaches_the_bridge()
    {
        await using var client = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(_baseAddress, ServerSettings.McpPath),
            TransportMode = HttpTransportMode.StreamableHttp,
        }));

        var tools = await client.ListToolsAsync();
        var result = await client.CallToolAsync("se2_find_types", new Dictionary<string, object?> { ["pattern"] = "Cube" });

        Assert.Equal(10, tools.Count);
        Assert.Contains(tools, t => t.Name == "se2_ping");
        var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Equal("Cube", JsonNode.Parse(text)?["echo"]?["pattern"]?.GetValue<string>());
    }

    [Fact]
    public async Task Refuses_a_request_from_a_foreign_web_origin()
    {
        using var http = new HttpClient();
        using var request = InitializeRequest();
        request.Headers.Add("Origin", "https://example.com");

        using var response = await http.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Refuses_a_request_for_a_foreign_host_name()
    {
        using var http = new HttpClient();
        using var request = InitializeRequest();
        request.Headers.Host = "attacker.example";

        using var response = await http.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Accepts_a_request_from_a_local_origin()
    {
        using var http = new HttpClient();
        using var request = InitializeRequest();
        request.Headers.Add("Origin", $"http://localhost:{_baseAddress.Port}");

        using var response = await http.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private HttpRequestMessage InitializeRequest()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri(_baseAddress, ServerSettings.McpPath))
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}""",
                System.Text.Encoding.UTF8,
                "application/json"),
        };
        request.Headers.Add("Accept", "application/json, text/event-stream");
        return request;
    }

    public async Task DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        await _bridge.DisposeAsync();
    }
}
