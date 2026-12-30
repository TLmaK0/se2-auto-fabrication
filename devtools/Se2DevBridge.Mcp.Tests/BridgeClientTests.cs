using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;

namespace Se2DevBridge.Mcp.Tests;

public class BridgeClientTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Sends_the_request_straight_away_with_no_handshake()
    {
        await using var bridge = new FakeBridge(FakeBridge.Echo);
        await using var client = new BridgeClient(bridge.Options(), TestTimeout);

        var result = await client.CallAsync("ping");

        Assert.Equal("ping", result?["op"]?.GetValue<string>());
        var line = Assert.Single(bridge.Lines);
        Assert.StartsWith("{\"id\":", line);
        var request = Assert.Single(bridge.Requests);
        Assert.Equal("ping", request["op"]?.GetValue<string>());
        Assert.True(request["id"]?.GetValue<int>() > 0);
    }

    [Fact]
    public async Task Connects_lazily()
    {
        await using var bridge = new FakeBridge(FakeBridge.Echo);
        await using var client = new BridgeClient(bridge.Options(), TestTimeout);

        await Task.Delay(100);
        Assert.Equal(0, bridge.ConnectionCount);

        await client.CallAsync("ping");
        await client.CallAsync("ping");
        Assert.Equal(1, bridge.ConnectionCount);
    }

    [Fact]
    public async Task Passes_the_arguments_through_next_to_id_and_op()
    {
        await using var bridge = new FakeBridge(FakeBridge.Echo);
        await using var client = new BridgeClient(bridge.Options(), TestTimeout);

        var result = await client.CallAsync("find_types", new JsonObject { ["pattern"] = "Cube", ["timeout_ms"] = 1000 });

        var echo = result!["echo"]!;
        Assert.Equal("find_types", echo["op"]?.GetValue<string>());
        Assert.Equal("Cube", echo["pattern"]?.GetValue<string>());
        Assert.Equal(1000, echo["timeout_ms"]?.GetValue<int>());
    }

    [Fact]
    public async Task Responses_are_matched_to_requests_by_id_even_out_of_order()
    {
        var held = new List<(JsonObject Request, FakeConnection Connection)>();
        await using var bridge = new FakeBridge(async (request, connection) =>
        {
            lock (held)
            {
                held.Add((request, connection));
                if (held.Count < 2)
                {
                    return;
                }
            }

            // Answer the second request first, then the first.
            await connection.ReplyAsync(held[1].Request, held[1].Request["pattern"]!.DeepClone());
            await connection.ReplyAsync(held[0].Request, held[0].Request["pattern"]!.DeepClone());
        });
        await using var client = new BridgeClient(bridge.Options(), TestTimeout);

        var first = client.CallAsync("find_types", new JsonObject { ["pattern"] = "first" });
        var second = client.CallAsync("find_types", new JsonObject { ["pattern"] = "second" });

        Assert.Equal("first", (await first)?.GetValue<string>());
        Assert.Equal("second", (await second)?.GetValue<string>());
    }

    [Fact]
    public async Task A_bridge_error_passes_through_with_its_message_and_stack()
    {
        await using var bridge = new FakeBridge((request, connection) =>
            connection.FailAsync(request, "MissingMemberException: Foo", "at Some.Type.Foo()"));
        await using var client = new BridgeClient(bridge.Options(), TestTimeout);

        var error = await Assert.ThrowsAsync<BridgeRemoteException>(
            () => client.CallAsync("get", new JsonObject { ["member"] = "Foo" }));

        Assert.Equal("MissingMemberException: Foo", error.Error);
        Assert.Equal("at Some.Type.Foo()", error.RemoteStack);
        Assert.Contains("MissingMemberException: Foo", error.Message);
    }

    [Fact]
    public async Task A_call_without_an_answer_times_out()
    {
        await using var bridge = new FakeBridge((_, _) => Task.CompletedTask);
        await using var client = new BridgeClient(bridge.Options(), TimeSpan.FromMilliseconds(300));

        await Assert.ThrowsAsync<BridgeTimeoutException>(() => client.CallAsync("ping"));
    }

    [Fact]
    public async Task The_call_timeout_grows_with_the_timeout_ms_given_to_the_bridge()
    {
        await using var bridge = new FakeBridge(async (request, connection) =>
        {
            await Task.Delay(600);
            await FakeBridge.Echo(request, connection);
        });
        await using var client = new BridgeClient(bridge.Options(), TimeSpan.FromMilliseconds(200));

        var result = await client.CallAsync("await", new JsonObject { ["ref"] = 1, ["timeout_ms"] = 1000 });

        Assert.Equal("await", result?["op"]?.GetValue<string>());
    }

    [Fact]
    public async Task A_late_answer_after_a_timeout_does_not_break_the_next_call()
    {
        var calls = 0;
        await using var bridge = new FakeBridge(async (request, connection) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                _ = Task.Delay(500).ContinueWith(_ => connection.ReplyAsync(request, "late"));
                return;
            }

            await connection.ReplyAsync(request, "fresh");
        });
        await using var client = new BridgeClient(bridge.Options(), TimeSpan.FromMilliseconds(200));

        await Assert.ThrowsAsync<BridgeTimeoutException>(() => client.CallAsync("ping"));
        await Task.Delay(500);

        Assert.Equal("fresh", (await client.CallAsync("ping"))?.GetValue<string>());
    }

    [Fact]
    public async Task Reconnects_after_the_bridge_drops_the_connection()
    {
        var calls = 0;
        await using var bridge = new FakeBridge(async (request, connection) =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                connection.Close();
                return;
            }

            await FakeBridge.Echo(request, connection);
        });
        await using var client = new BridgeClient(bridge.Options(), TestTimeout);

        var dropped = await Assert.ThrowsAsync<BridgeUnavailableException>(() => client.CallAsync("ping"));
        Assert.Contains(BridgeUnavailableException.Hint, dropped.Message);

        var result = await client.CallAsync("ping");

        Assert.Equal("ping", result?["op"]?.GetValue<string>());
        Assert.Equal(2, bridge.ConnectionCount);
    }

    [Fact]
    public async Task Reconnects_once_the_bridge_comes_back()
    {
        var port = FreePort();
        await using var client = new BridgeClient(new BridgeOptions("127.0.0.1", port), TestTimeout);

        await Assert.ThrowsAsync<BridgeUnavailableException>(() => client.CallAsync("ping"));

        await using var bridge = new FakeBridge(FakeBridge.Echo, port);
        var result = await client.CallAsync("ping");

        Assert.Equal("ping", result?["op"]?.GetValue<string>());
    }

    [Fact]
    public async Task An_unreachable_bridge_says_the_game_is_not_running_or_the_bridge_is_not_loaded()
    {
        await using var client = new BridgeClient(new BridgeOptions("127.0.0.1", FreePort()), TestTimeout);

        var error = await Assert.ThrowsAsync<BridgeUnavailableException>(() => client.CallAsync("ping"));

        Assert.Contains("game not running or Se2DevBridge not loaded", error.Message);
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}
