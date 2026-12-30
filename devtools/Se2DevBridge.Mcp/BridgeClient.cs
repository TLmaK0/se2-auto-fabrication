using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Se2DevBridge.Mcp;

/// <summary>
/// Line-delimited JSON client for the Se2DevBridge plugin. Connects on first use over TCP, matches answers to requests by id, and reconnects on the next call after the connection drops.
/// </summary>
public sealed class BridgeClient : IAsyncDisposable
{
    public static readonly TimeSpan DefaultCallTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Extra time on top of a "timeout_ms" handed to the bridge, so the bridge reports its own timeout first.</summary>
    public static readonly TimeSpan BridgeTimeoutGrace = TimeSpan.FromSeconds(5);

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly BridgeOptions _options;
    private readonly TimeSpan _defaultTimeout;
    private readonly SemaphoreSlim _connectLock = new(1, 1);
    private Connection? _connection;
    private int _nextId;
    private bool _disposed;

    public BridgeClient(BridgeOptions options, TimeSpan? defaultTimeout = null)
    {
        _options = options;
        _defaultTimeout = defaultTimeout ?? DefaultCallTimeout;
    }

    /// <summary>Sends <c>{"id":..,"op":op,...args}</c> and returns the "result" of the matching answer.</summary>
    public async Task<JsonNode?> CallAsync(string op, JsonObject? args = null, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var timeout = TimeoutFor(args);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);

        try
        {
            var connection = await GetConnectionAsync(deadline.Token, cancellationToken);
            var id = Interlocked.Increment(ref _nextId);
            var request = new JsonObject { ["id"] = id, ["op"] = op };
            if (args is not null)
            {
                foreach (var (name, value) in args)
                {
                    request[name] = value?.DeepClone();
                }
            }

            var answer = connection.Register(id);
            try
            {
                await connection.SendAsync(request.ToJsonString(), deadline.Token);
                return Unwrap(op, await answer.WaitAsync(deadline.Token));
            }
            finally
            {
                connection.Forget(id);
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new BridgeTimeoutException(op, timeout);
        }
    }

    private TimeSpan TimeoutFor(JsonObject? args)
    {
        if (args?["timeout_ms"] is JsonValue value && value.TryGetValue<int>(out var bridgeTimeoutMs) && bridgeTimeoutMs > 0)
        {
            var wanted = TimeSpan.FromMilliseconds(bridgeTimeoutMs) + BridgeTimeoutGrace;
            return wanted > _defaultTimeout ? wanted : _defaultTimeout;
        }

        return _defaultTimeout;
    }

    private static JsonNode? Unwrap(string op, JsonObject response)
    {
        if (response["ok"] is JsonValue ok && ok.TryGetValue<bool>(out var isOk) && isOk)
        {
            return response["result"]?.DeepClone();
        }

        var error = response["error"]?.ToString() ?? "the bridge answered ok:false without an error";
        throw new BridgeRemoteException(op, error, response["stack"]?.ToString());
    }

    private async Task<Connection> GetConnectionAsync(CancellationToken deadline, CancellationToken caller)
    {
        var current = _connection;
        if (current is { IsAlive: true })
        {
            return current;
        }

        await _connectLock.WaitAsync(deadline);
        try
        {
            if (_connection is { IsAlive: true } fresh)
            {
                return fresh;
            }

            if (_connection is not null)
            {
                await _connection.DisposeAsync();
                _connection = null;
            }

            _connection = await Connection.OpenAsync(_options, deadline, caller);
            return _connection;
        }
        finally
        {
            _connectLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        _connectLock.Dispose();
    }

    private sealed class Connection : IAsyncDisposable
    {
        private readonly BridgeOptions _options;
        private readonly Socket _socket;
        private readonly StreamReader _reader;
        private readonly StreamWriter _writer;
        private readonly SemaphoreSlim _writeLock = new(1, 1);
        private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonObject>> _pending = new();
        private readonly CancellationTokenSource _closing = new();
        private Task _readLoop = Task.CompletedTask;
        private volatile bool _dead;

        private Connection(BridgeOptions options, Socket socket)
        {
            _options = options;
            _socket = socket;
            var stream = new NetworkStream(socket, ownsSocket: true);
            _reader = new StreamReader(stream, Utf8);
            _writer = new StreamWriter(stream, Utf8) { NewLine = "\n", AutoFlush = true };
        }

        public bool IsAlive => !_dead;

        public static async Task<Connection> OpenAsync(BridgeOptions options, CancellationToken deadline, CancellationToken caller)
        {
            var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            var endPoint = new DnsEndPoint(options.Host, options.Port);
            try
            {
                await socket.ConnectAsync(endPoint, deadline);
            }
            catch (Exception e) when (e is SocketException or IOException)
            {
                socket.Dispose();
                throw new BridgeUnavailableException(options.Endpoint, e.Message, e);
            }
            catch (OperationCanceledException) when (!caller.IsCancellationRequested)
            {
                socket.Dispose();
                throw new BridgeUnavailableException(options.Endpoint, "timed out while connecting");
            }
            catch
            {
                socket.Dispose();
                throw;
            }

            var connection = new Connection(options, socket);
            connection._readLoop = connection.ReadLoopAsync();
            return connection;
        }

        public Task<JsonObject> Register(int id)
        {
            var answer = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = answer;
            if (_dead && _pending.TryRemove(id, out _))
            {
                answer.TrySetException(Dropped("connection already closed"));
            }

            return answer.Task;
        }

        public void Forget(int id) => _pending.TryRemove(id, out _);

        public async Task SendAsync(string line, CancellationToken cancellationToken)
        {
            await _writeLock.WaitAsync(cancellationToken);
            try
            {
                await _writer.WriteLineAsync(line.AsMemory(), cancellationToken);
            }
            catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
            {
                Fail($"send failed: {e.Message}");
                throw Dropped($"send failed: {e.Message}");
            }
            finally
            {
                _writeLock.Release();
            }
        }

        private async Task ReadLoopAsync()
        {
            var reason = "connection closed by the bridge";
            try
            {
                while (true)
                {
                    var line = await _reader.ReadLineAsync(_closing.Token);
                    if (line is null)
                    {
                        break;
                    }

                    if (TryParseResponse(line, out var id, out var response) && _pending.TryRemove(id, out var answer))
                    {
                        answer.TrySetResult(response);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                reason = "connection closed";
            }
            catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
            {
                reason = $"connection lost: {e.Message}";
            }

            Fail(reason);
        }

        private static bool TryParseResponse(string line, out int id, out JsonObject response)
        {
            id = 0;
            response = null!;
            try
            {
                if (JsonNode.Parse(line) is JsonObject obj && obj["id"] is JsonValue idValue && idValue.TryGetValue(out id))
                {
                    response = obj;
                    return true;
                }
            }
            catch (JsonException)
            {
            }

            return false;
        }

        private void Fail(string reason)
        {
            _dead = true;
            foreach (var id in _pending.Keys)
            {
                if (_pending.TryRemove(id, out var answer))
                {
                    answer.TrySetException(Dropped(reason));
                }
            }
        }

        private BridgeUnavailableException Dropped(string reason) => new(_options.Endpoint, reason);

        public async ValueTask DisposeAsync()
        {
            _dead = true;
            await _closing.CancelAsync();
            _socket.Dispose();
            await _readLoop;
            Fail("client disposed");
            _closing.Dispose();
            _writeLock.Dispose();
        }
    }
}
