namespace Se2DevBridge.Mcp;

/// <summary>How Claude reaches this MCP server.</summary>
public enum McpTransport
{
    /// <summary>stdin/stdout, for a Claude Code that starts the server itself.</summary>
    Stdio,

    /// <summary>Streamable HTTP on 127.0.0.1, for a client that connects to a URL.</summary>
    Http,
}

/// <summary>MCP transport settings. Arguments override environment variables.</summary>
public sealed record ServerSettings(McpTransport Transport, int HttpPort)
{
    public const string TransportVariable = "SE2DEVBRIDGE_MCP_TRANSPORT";
    public const string HttpPortVariable = "SE2DEVBRIDGE_MCP_PORT";
    public const int DefaultHttpPort = 8766;
    public const string McpPath = "/mcp";

    public const string Usage =
        "Usage: Se2DevBridge.Mcp [--transport stdio|http] [--http-port <port>]\n"
        + "  Environment: SE2DEVBRIDGE_HOST, SE2DEVBRIDGE_PORT (bridge, default 127.0.0.1:8765),\n"
        + "               SE2DEVBRIDGE_MCP_TRANSPORT, SE2DEVBRIDGE_MCP_PORT (MCP over HTTP, default 8766).";

    public static ServerSettings Parse(string[] args, Func<string, string?> getVariable)
    {
        var transportText = getVariable(TransportVariable);
        var transportSource = TransportVariable;
        var portText = getVariable(HttpPortVariable);
        var portSource = HttpPortVariable;

        for (var i = 0; i < args.Length; i++)
        {
            var (name, value) = Split(args[i]);
            switch (name)
            {
                case "--transport":
                    transportText = value ?? Next(args, ref i, name);
                    transportSource = name;
                    break;
                case "--http-port":
                    portText = value ?? Next(args, ref i, name);
                    portSource = name;
                    break;
                default:
                    throw new BridgeConfigException($"Unknown argument '{args[i]}'.\n{Usage}");
            }
        }

        var transport = string.IsNullOrWhiteSpace(transportText) ? McpTransport.Stdio : transportText.Trim().ToLowerInvariant() switch
        {
            "stdio" => McpTransport.Stdio,
            "http" => McpTransport.Http,
            _ => throw new BridgeConfigException($"{transportSource} must be 'stdio' or 'http', got '{transportText}'."),
        };

        return new ServerSettings(transport, Ports.Parse(portSource, portText, DefaultHttpPort));
    }

    private static (string Name, string? Value) Split(string arg)
    {
        var equals = arg.IndexOf('=');
        return equals < 0 ? (arg, null) : (arg[..equals], arg[(equals + 1)..]);
    }

    private static string Next(string[] args, ref int i, string name)
    {
        if (i + 1 >= args.Length)
        {
            throw new BridgeConfigException($"{name} needs a value.\n{Usage}");
        }

        return args[++i];
    }
}
