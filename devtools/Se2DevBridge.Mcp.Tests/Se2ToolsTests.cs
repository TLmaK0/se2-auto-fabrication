using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;

namespace Se2DevBridge.Mcp.Tests;

public class Se2ToolsTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Get_sends_target_member_and_index_and_returns_the_result_as_json_text()
    {
        await using var bridge = new FakeBridge((request, connection) =>
            connection.ReplyAsync(request, new JsonObject { ["ref"] = 7, ["type"] = "Game.Grid", ["str"] = "Grid A" }));
        await using var client = new BridgeClient(bridge.Options(), TestTimeout);

        var text = await Se2Tools.Get(client, Json("""{"type":"Game.Session"}"""), "Grids", Json("0"), timeoutMs: 1500);

        var request = Assert.Single(bridge.Requests);
        Assert.Equal("get", request["op"]?.GetValue<string>());
        Assert.Equal("Game.Session", request["target"]?["type"]?.GetValue<string>());
        Assert.Equal("Grids", request["member"]?.GetValue<string>());
        Assert.Equal(0, request["index"]?.GetValue<int>());
        Assert.Equal(1500, request["timeout_ms"]?.GetValue<int>());
        Assert.Equal(7, JsonNode.Parse(text)?["ref"]?.GetValue<int>());
    }

    [Fact]
    public async Task Optional_arguments_left_out_are_not_sent()
    {
        await using var bridge = new FakeBridge(FakeBridge.Echo);
        await using var client = new BridgeClient(bridge.Options(), TestTimeout);

        await Se2Tools.Members(client, "Game.Session");

        var request = Assert.Single(bridge.Requests);
        Assert.False(request.ContainsKey("pattern"));
        Assert.False(request.ContainsKey("timeout_ms"));
    }

    [Fact]
    public async Task Invoke_sends_encoded_arguments_unchanged()
    {
        await using var bridge = new FakeBridge(FakeBridge.Echo);
        await using var client = new BridgeClient(bridge.Options(), TestTimeout);

        await Se2Tools.Invoke(
            client,
            Json("""{"ref":3}"""),
            "Load",
            [Json("1"), Json("""{"guid":"00000000-0000-0000-0000-000000000001"}"""), Json("""{"enum":"Game.Mode","value":"Fast"}"""), Json("null")],
            Json("""["System.String"]"""));

        var request = Assert.Single(bridge.Requests);
        Assert.Equal(
            """[1,{"guid":"00000000-0000-0000-0000-000000000001"},{"enum":"Game.Mode","value":"Fast"},null]""",
            request["args"]?.ToJsonString());
        Assert.Equal("""["System.String"]""", request["generic"]?.ToJsonString());
        Assert.Equal(3, request["target"]?["ref"]?.GetValue<int>());
    }

    [Fact]
    public async Task Set_to_null_sends_an_explicit_null_value()
    {
        await using var bridge = new FakeBridge(FakeBridge.Echo);
        await using var client = new BridgeClient(bridge.Options(), TestTimeout);

        await Se2Tools.Set(client, Json("""{"ref":4}"""), "Name", Json("null"));

        var request = Assert.Single(bridge.Requests);
        Assert.True(request.ContainsKey("value"));
        Assert.Null(request["value"]);
    }

    [Fact]
    public async Task New_without_arguments_sends_an_empty_args_array()
    {
        await using var bridge = new FakeBridge(FakeBridge.Echo);
        await using var client = new BridgeClient(bridge.Options(), TestTimeout);

        await Se2Tools.New(client, "Game.Thing");

        Assert.Equal("[]", Assert.Single(bridge.Requests)["args"]?.ToJsonString());
    }

    [Fact]
    public async Task Release_with_all_sends_release_all()
    {
        await using var bridge = new FakeBridge(FakeBridge.Echo);
        await using var client = new BridgeClient(bridge.Options(), TestTimeout);

        await Se2Tools.Release(client, all: true);
        await Se2Tools.Release(client, refs: [1, 2]);

        var requests = bridge.Requests.ToArray();
        Assert.Equal("release_all", requests[0]["op"]?.GetValue<string>());
        Assert.Equal("release", requests[1]["op"]?.GetValue<string>());
        Assert.Equal("[1,2]", requests[1]["refs"]?.ToJsonString());
    }

    [Fact]
    public async Task Release_without_refs_or_all_is_refused_before_reaching_the_bridge()
    {
        await using var bridge = new FakeBridge(FakeBridge.Echo);
        await using var client = new BridgeClient(bridge.Options(), TestTimeout);

        await Assert.ThrowsAsync<McpException>(() => Se2Tools.Release(client));
        Assert.Empty(bridge.Requests);
    }

    [Fact]
    public async Task A_bridge_error_becomes_a_tool_error_with_message_and_stack()
    {
        await using var bridge = new FakeBridge((request, connection) =>
            connection.FailAsync(request, "NullReferenceException", "at Game.Thing.Do()"));
        await using var client = new BridgeClient(bridge.Options(), TestTimeout);

        var error = await Assert.ThrowsAsync<McpException>(() => Se2Tools.Ping(client));

        Assert.Contains("NullReferenceException", error.Message);
        Assert.Contains("at Game.Thing.Do()", error.Message);
    }

    [Fact]
    public async Task An_unreachable_bridge_becomes_a_tool_error_that_says_why()
    {
        await using var client = new BridgeClient(new BridgeOptions("127.0.0.1", 1), TestTimeout);

        var error = await Assert.ThrowsAsync<McpException>(() => Se2Tools.Ping(client));

        Assert.Contains("game not running or Se2DevBridge not loaded", error.Message);
    }

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
