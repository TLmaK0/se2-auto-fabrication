namespace Se2DevBridge.Mcp;

/// <summary>Where the Se2DevBridge plugin listens (plain TCP, no token).</summary>
public sealed record BridgeOptions(string Host, int Port)
{
    public const string HostVariable = "SE2DEVBRIDGE_HOST";
    public const string PortVariable = "SE2DEVBRIDGE_PORT";
    public const string DefaultHost = "127.0.0.1";
    public const int DefaultPort = 8765;

    public string Endpoint => $"{Host}:{Port}";

    /// <summary>Reads the configuration from environment variables.</summary>
    public static BridgeOptions FromEnvironment(Func<string, string?> getVariable)
    {
        var host = getVariable(HostVariable);
        host = string.IsNullOrWhiteSpace(host) ? DefaultHost : host.Trim();
        return new BridgeOptions(host, Ports.Parse(PortVariable, getVariable(PortVariable), DefaultPort));
    }
}

internal static class Ports
{
    public static int Parse(string source, string? text, int fallback)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return fallback;
        }

        if (!int.TryParse(text, out var port) || port is < 1 or > 65535)
        {
            throw new BridgeConfigException($"{source} must be a TCP port between 1 and 65535, got '{text}'.");
        }

        return port;
    }
}
