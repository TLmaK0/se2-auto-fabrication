using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Se2DevBridge.Mcp;

public static class Program
{
    public static void ConfigureServer(McpServerOptions options)
    {
        options.ServerInfo = new Implementation { Name = "se2-devbridge", Version = "0.1.0" };
        options.ServerInstructions =
            "Drives a running Space Engineers 2 game through the Se2DevBridge dev plugin. "
            + "Start with se2_ping, discover types with se2_find_types and se2_members, then use se2_get, se2_set, "
            + "se2_invoke and se2_new. Objects come back as refs; release them with se2_release when done.";
    }

    public static async Task<int> Main(string[] args)
    {
        BridgeOptions bridge;
        ServerSettings settings;
        try
        {
            bridge = BridgeOptions.FromEnvironment(Environment.GetEnvironmentVariable);
            settings = ServerSettings.Parse(args, Environment.GetEnvironmentVariable);
        }
        catch (BridgeConfigException e)
        {
            await Console.Error.WriteLineAsync($"Se2DevBridge.Mcp: {e.Message}");
            return 2;
        }

        if (settings.Transport == McpTransport.Http)
        {
            await using var app = BuildHttpServer(bridge, settings.HttpPort);
            await app.RunAsync();
            return 0;
        }

        await BuildStdioServer(bridge).RunAsync();
        return 0;
    }

    /// <summary>MCP over stdin/stdout. stdout carries the protocol, so every log line goes to stderr.</summary>
    public static IHost BuildStdioServer(BridgeOptions bridge)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
        AddBridge(builder.Services, bridge);
        builder.Services.AddMcpServer(ConfigureServer)
            .WithStdioServerTransport()
            .WithTools<Se2Tools>();
        return builder.Build();
    }

    /// <summary>
    /// MCP over Streamable HTTP at <c>http://127.0.0.1:{port}/mcp</c>, bound to loopback only. Requests naming
    /// a foreign Host or coming from a foreign web Origin are refused, so a web page cannot drive the game.
    /// Port 0 picks a free port.
    /// </summary>
    public static WebApplication BuildHttpServer(BridgeOptions bridge, int port)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.WebHost.UseKestrelCore().ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, port));
        builder.Services.AddRoutingCore();
        builder.Logging.AddConsole();
        AddBridge(builder.Services, bridge);
        builder.Services.AddMcpServer(ConfigureServer)
            .WithHttpTransport()
            .WithTools<Se2Tools>();

        var app = builder.Build();
        app.Use(async (context, next) =>
        {
            if (!LocalRequest.IsAllowed(context.Request))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await next(context);
        });
        app.UseRouting();
        app.MapMcp(ServerSettings.McpPath);
        return app;
    }

    private static void AddBridge(IServiceCollection services, BridgeOptions bridge)
    {
        services.AddSingleton(bridge);
        services.AddSingleton(_ => new BridgeClient(bridge));
    }
}

/// <summary>Accepts only requests addressed to a loopback host name and, when an Origin is sent, from a loopback origin.</summary>
internal static class LocalRequest
{
    public static bool IsAllowed(HttpRequest request)
    {
        if (!IsLoopbackHost(request.Host.Host))
        {
            return false;
        }

        var origin = request.Headers.Origin.ToString();
        return origin.Length == 0
            || (Uri.TryCreate(origin, UriKind.Absolute, out var uri) && IsLoopbackHost(uri.Host));
    }

    private static bool IsLoopbackHost(string host) =>
        host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
        || (IPAddress.TryParse(host.Trim('[', ']'), out var address) && IPAddress.IsLoopback(address));
}
