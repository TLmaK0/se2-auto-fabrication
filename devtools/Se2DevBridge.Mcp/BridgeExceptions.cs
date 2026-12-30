namespace Se2DevBridge.Mcp;

/// <summary>Base type for every failure the bridge client reports.</summary>
public class BridgeException : Exception
{
    public BridgeException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>The bridge could not be reached, or the connection dropped mid-call.</summary>
public sealed class BridgeUnavailableException : BridgeException
{
    public const string Hint = "game not running or Se2DevBridge not loaded";

    public BridgeUnavailableException(string endpoint, string detail, Exception? inner = null)
        : base($"Se2DevBridge at {endpoint} is not reachable ({Hint}): {detail}", inner)
    {
    }
}

/// <summary>The bridge did not answer within the per-call timeout.</summary>
public sealed class BridgeTimeoutException : BridgeException
{
    public BridgeTimeoutException(string op, TimeSpan timeout)
        : base($"Se2DevBridge did not answer '{op}' within {(int)timeout.TotalMilliseconds} ms")
    {
    }
}

/// <summary>The bridge answered with ok:false; carries its error and stack unchanged.</summary>
public sealed class BridgeRemoteException : BridgeException
{
    public BridgeRemoteException(string op, string error, string? stack)
        : base($"Se2DevBridge '{op}' failed: {error}")
    {
        Error = error;
        RemoteStack = stack;
    }

    public string Error { get; }

    public string? RemoteStack { get; }
}

/// <summary>Configuration is invalid; the server refuses to start.</summary>
public sealed class BridgeConfigException : BridgeException
{
    public BridgeConfigException(string message)
        : base(message)
    {
    }
}
