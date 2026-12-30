using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Se2DevBridge.Mcp;

/// <summary>One MCP tool per Se2DevBridge op. Every result is the bridge's "result" as JSON text.</summary>
[McpServerToolType]
public sealed class Se2Tools
{
    private const string EncodingNote =
        " Values come back encoded: primitives, strings, Guids and enums as plain JSON; objects as "
        + "{\"ref\":n,\"type\":\"..\",\"str\":\"..\"}; enumerables also carry \"count\" and up to 50 encoded items.";

    private const string TargetDescription =
        "What to act on: {\"type\":\"Full.Type.Name\"} for a static member, or {\"ref\":n} for an object returned earlier.";

    private const string ArgsDescription =
        "Arguments in order. Each is a JSON primitive, null, {\"ref\":n}, {\"guid\":\"..\"}, "
        + "{\"enum\":\"Full.Type\",\"value\":\"Name\"} or {\"type\":\"Full.Type\"}.";

    private const string TimeoutDescription =
        "Optional timeout in milliseconds for the bridge to run this op. The client waits this long plus a few seconds.";

    [McpServerTool(Name = "se2_ping", ReadOnly = true, Idempotent = true)]
    [Description("Check that the Space Engineers 2 game is running and the Se2DevBridge plugin answers.")]
    public static Task<string> Ping(
        BridgeClient bridge,
        [Description(TimeoutDescription)] int? timeoutMs = null,
        CancellationToken cancellationToken = default) =>
        CallAsync(bridge, "ping", new JsonObject(), timeoutMs, cancellationToken);

    [McpServerTool(Name = "se2_find_types", ReadOnly = true, Idempotent = true)]
    [Description("Find loaded game types whose full name matches a pattern. Use it to discover the type names the other tools need.")]
    public static Task<string> FindTypes(
        BridgeClient bridge,
        [Description("Pattern matched against full type names, as the bridge interprets it (for example a substring such as \"CubeGrid\").")] string pattern,
        [Description(TimeoutDescription)] int? timeoutMs = null,
        CancellationToken cancellationToken = default) =>
        CallAsync(bridge, "find_types", new JsonObject { ["pattern"] = pattern }, timeoutMs, cancellationToken);

    [McpServerTool(Name = "se2_members", ReadOnly = true, Idempotent = true)]
    [Description("List the fields, properties and methods of a type, optionally filtered by a name pattern.")]
    public static Task<string> Members(
        BridgeClient bridge,
        [Description("Full type name, for example as returned by se2_find_types.")] string type,
        [Description("Optional pattern to filter member names.")] string? pattern = null,
        [Description(TimeoutDescription)] int? timeoutMs = null,
        CancellationToken cancellationToken = default) =>
        CallAsync(bridge, "members", With(Args(("type", type)), "pattern", pattern), timeoutMs, cancellationToken);

    [McpServerTool(Name = "se2_get", ReadOnly = true)]
    [Description("Read a field or property (static or on an instance), optionally indexed." + EncodingNote)]
    public static Task<string> Get(
        BridgeClient bridge,
        [Description(TargetDescription)] JsonElement target,
        [Description("Field or property name.")] string member,
        [Description("Optional index for an indexer or list element, encoded like an argument.")] JsonElement? index = null,
        [Description(TimeoutDescription)] int? timeoutMs = null,
        CancellationToken cancellationToken = default) =>
        CallAsync(bridge, "get", With(Args(("target", Node(target)), ("member", member)), "index", index), timeoutMs, cancellationToken);

    [McpServerTool(Name = "se2_set", Destructive = true)]
    [Description("Write a field or property (static or on an instance) inside the running game.")]
    public static Task<string> Set(
        BridgeClient bridge,
        [Description(TargetDescription)] JsonElement target,
        [Description("Field or property name.")] string member,
        [Description("New value, encoded like an argument: a JSON primitive, null, {\"ref\":n}, {\"guid\":\"..\"}, {\"enum\":\"Full.Type\",\"value\":\"Name\"} or {\"type\":\"Full.Type\"}.")] JsonElement value,
        [Description(TimeoutDescription)] int? timeoutMs = null,
        CancellationToken cancellationToken = default) =>
        CallAsync(bridge, "set", Args(("target", Node(target)), ("member", member), ("value", Node(value))), timeoutMs, cancellationToken);

    [McpServerTool(Name = "se2_invoke", Destructive = true)]
    [Description("Call a method (static or on an instance) inside the running game and return its result. "
        + "When the method has ref or out parameters the result is {\"return\":..,\"byref\":[..]}: the return value plus the final value of every ref/out parameter in order. "
        + "A returned Task can be waited on with se2_await." + EncodingNote)]
    public static Task<string> Invoke(
        BridgeClient bridge,
        [Description(TargetDescription)] JsonElement target,
        [Description("Method name.")] string member,
        [Description(ArgsDescription)] JsonElement[]? args = null,
        [Description("Optional generic type arguments for a generic method, passed to the bridge unchanged (usually an array of full type names).")] JsonElement? generic = null,
        [Description(TimeoutDescription)] int? timeoutMs = null,
        CancellationToken cancellationToken = default) =>
        CallAsync(
            bridge,
            "invoke",
            With(Args(("target", Node(target)), ("member", member), ("args", Array(args))), "generic", generic),
            timeoutMs,
            cancellationToken);

    [McpServerTool(Name = "se2_new", Destructive = true)]
    [Description("Construct a new instance of a type inside the running game and return a reference to it." + EncodingNote)]
    public static Task<string> New(
        BridgeClient bridge,
        [Description("Full type name to construct.")] string type,
        [Description(ArgsDescription)] JsonElement[]? args = null,
        [Description(TimeoutDescription)] int? timeoutMs = null,
        CancellationToken cancellationToken = default) =>
        CallAsync(bridge, "new", Args(("type", type), ("args", Array(args))), timeoutMs, cancellationToken);

    [McpServerTool(Name = "se2_await")]
    [Description("Wait for a Task the game returned earlier (by ref) to finish, and return its result. "
        + "Game tasks are single-await: each ref can be awaited only once, so keep the result of the first se2_await." + EncodingNote)]
    public static Task<string> Await(
        BridgeClient bridge,
        [Description("The ref of the Task to wait for.")] int @ref,
        [Description("How long the bridge waits for the Task, in milliseconds.")] int timeoutMs = 30000,
        CancellationToken cancellationToken = default) =>
        CallAsync(bridge, "await", new JsonObject { ["ref"] = @ref }, timeoutMs, cancellationToken);

    [McpServerTool(Name = "se2_release", Idempotent = true)]
    [Description("Release object refs the bridge holds so the game can collect them. Pass refs, or all=true to release every ref.")]
    public static Task<string> Release(
        BridgeClient bridge,
        [Description("Refs to release.")] int[]? refs = null,
        [Description("Release every ref the bridge holds (refs is then ignored).")] bool all = false,
        [Description(TimeoutDescription)] int? timeoutMs = null,
        CancellationToken cancellationToken = default)
    {
        if (all)
        {
            return CallAsync(bridge, "release_all", new JsonObject(), timeoutMs, cancellationToken);
        }

        if (refs is null || refs.Length == 0)
        {
            throw new McpException("se2_release needs refs to release, or all=true.");
        }

        return CallAsync(bridge, "release", new JsonObject { ["refs"] = new JsonArray([.. refs.Select(r => (JsonNode)r)]) }, timeoutMs, cancellationToken);
    }

    [McpServerTool(Name = "se2_log_tail", ReadOnly = true)]
    [Description("Return the last lines of the game log.")]
    public static Task<string> LogTail(
        BridgeClient bridge,
        [Description("How many lines to return.")] int lines = 100,
        [Description(TimeoutDescription)] int? timeoutMs = null,
        CancellationToken cancellationToken = default) =>
        CallAsync(bridge, "log_tail", new JsonObject { ["lines"] = lines }, timeoutMs, cancellationToken);

    private static async Task<string> CallAsync(BridgeClient bridge, string op, JsonObject args, int? timeoutMs, CancellationToken cancellationToken)
    {
        if (timeoutMs is not null)
        {
            args["timeout_ms"] = timeoutMs.Value;
        }

        try
        {
            var result = await bridge.CallAsync(op, args, cancellationToken);
            return result?.ToJsonString() ?? "null";
        }
        catch (BridgeRemoteException e) when (e.RemoteStack is { Length: > 0 })
        {
            throw new McpException($"{e.Message}\n{e.RemoteStack}", e);
        }
        catch (BridgeException e)
        {
            throw new McpException(e.Message, e);
        }
    }

    /// <summary>Builds the op arguments; every entry is sent, and a C# null is sent as JSON null.</summary>
    private static JsonObject Args(params (string Name, JsonNode? Value)[] entries)
    {
        var args = new JsonObject();
        foreach (var (name, value) in entries)
        {
            args[name] = value;
        }

        return args;
    }

    /// <summary>Adds an optional argument only when it was given.</summary>
    private static JsonObject With(JsonObject args, string name, string? value)
    {
        if (value is not null)
        {
            args[name] = value;
        }

        return args;
    }

    /// <summary>Adds an optional argument only when it was given.</summary>
    private static JsonObject With(JsonObject args, string name, JsonElement? element)
    {
        if (element is { } value)
        {
            args[name] = Node(value);
        }

        return args;
    }

    // JsonNode.Parse("null") is a C# null, which JsonObject and JsonArray write as JSON null.
    private static JsonNode? Node(JsonElement element) => JsonNode.Parse(element.GetRawText());

    // The protocol always carries "args"; a call without arguments sends an empty array.
    private static JsonArray Array(JsonElement[]? items) => new([.. (items ?? []).Select(Node)]);
}
