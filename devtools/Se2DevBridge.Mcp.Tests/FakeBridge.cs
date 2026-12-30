using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace Se2DevBridge.Mcp.Tests;

/// <summary>
/// In-process stand-in for the Se2DevBridge plugin: one JSON message per line, over TCP. Each request is handed to <c>onRequest</c>, which decides what to answer.
/// </summary>
internal sealed class FakeBridge : IAsyncDisposable
{
    private readonly Socket _listener;
    private readonly Func<JsonObject, FakeConnection, Task> _onRequest;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task> _connections = [];
    private readonly Task _acceptLoop;
    private int _connectionCount;

    /// <summary>Listens on TCP loopback, on <paramref name="port"/> or a free port.</summary>
    public FakeBridge(Func<JsonObject, FakeConnection, Task> onRequest, int port = 0)
    {
        _onRequest = onRequest;
        _listener = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        _listener.Bind(new IPEndPoint(IPAddress.Loopback, port));
        _listener.Listen();
        _acceptLoop = AcceptLoopAsync();
    }

    public int Port => ((IPEndPoint)_listener.LocalEndPoint!).Port;

    public int ConnectionCount => Volatile.Read(ref _connectionCount);

    public ConcurrentQueue<JsonObject> Requests { get; } = new();

    /// <summary>Every line received, in order, including any that are not requests.</summary>
    public ConcurrentQueue<string> Lines { get; } = new();

    public BridgeOptions Options() => new("127.0.0.1", Port);

    /// <summary>Answers every request with {"ok":true,"result":{"op":..,"echo":request}}.</summary>
    public static Task Echo(JsonObject request, FakeConnection connection) =>
        connection.ReplyAsync(request, new JsonObject { ["op"] = request["op"]?.GetValue<string>(), ["echo"] = request.DeepClone() });

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                var socket = await _listener.AcceptAsync(_stop.Token);
                Interlocked.Increment(ref _connectionCount);
                lock (_connections)
                {
                    _connections.Add(ServeAsync(socket));
                }
            }
        }
        catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException)
        {
        }
    }

    private async Task ServeAsync(Socket socket)
    {
        using var connection = new FakeConnection(socket);
        try
        {
            while (!_stop.IsCancellationRequested && !connection.Closed)
            {
                var line = await connection.ReadLineAsync(_stop.Token);
                if (line is null)
                {
                    return;
                }

                Lines.Enqueue(line);
                var request = JsonNode.Parse(line)!.AsObject();
                Requests.Enqueue(request);
                await _onRequest(request, connection);
            }
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException or SocketException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Dispose();
        await _acceptLoop;
        Task[] pending;
        lock (_connections)
        {
            pending = [.. _connections];
        }

        await Task.WhenAll(pending);
        _stop.Dispose();
    }
}

internal sealed class FakeConnection : IDisposable
{
    private readonly Socket _socket;
    private readonly StreamReader _reader;
    private readonly StreamWriter _writer;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public FakeConnection(Socket socket)
    {
        _socket = socket;
        var stream = new NetworkStream(socket, ownsSocket: false);
        _reader = new StreamReader(stream, new UTF8Encoding(false));
        _writer = new StreamWriter(stream, new UTF8Encoding(false)) { NewLine = "\n", AutoFlush = true };
    }

    public bool Closed { get; private set; }

    public Task<string?> ReadLineAsync(CancellationToken cancellationToken) => _reader.ReadLineAsync(cancellationToken).AsTask();

    public async Task WriteLineAsync(string line)
    {
        await _writeLock.WaitAsync();
        try
        {
            await _writer.WriteLineAsync(line);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public Task ReplyAsync(JsonObject request, JsonNode? result) =>
        WriteLineAsync(new JsonObject { ["id"] = request["id"]!.GetValue<int>(), ["ok"] = true, ["result"] = result }.ToJsonString());

    public Task FailAsync(JsonObject request, string error, string stack) =>
        WriteLineAsync(new JsonObject { ["id"] = request["id"]!.GetValue<int>(), ["ok"] = false, ["error"] = error, ["stack"] = stack }.ToJsonString());

    /// <summary>Drops the connection, as a crashing game or a dying tunnel would.</summary>
    public void Close()
    {
        Closed = true;
        _socket.Shutdown(SocketShutdown.Both);
        _socket.Close();
    }

    public void Dispose()
    {
        _socket.Dispose();
        _writeLock.Dispose();
    }
}
