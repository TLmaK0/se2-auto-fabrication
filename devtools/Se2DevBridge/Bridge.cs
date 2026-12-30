using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Se2DevBridge;

/// <summary>
/// TCP listener on 127.0.0.1 only, one client at a time, UTF-8 JSON one message per line.
/// There is no authentication (owner's decision): any local process that reaches the port can run
/// arbitrary code in the game. Load the plugin only while developing.
/// </summary>
internal sealed class Bridge : IDisposable
{
    private const int DefaultTimeoutMs = 10_000;
    private const int MaxTimeoutMs = 600_000;
    private const int MaxLine = 16 * 1024 * 1024;
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly TcpListener _listener;
    private readonly Reflector _reflector;
    private volatile bool _stopped;
    private TcpClient? _client;

    public Bridge(int port)
    {
        _listener = new TcpListener(IPAddress.Loopback, port);
        _reflector = new Reflector(new Codec(new Handles()));
    }

    public void Start()
    {
        _listener.Start(backlog: 1);
        new Thread(Run) { IsBackground = true, Name = Plugin.Name }.Start();
    }

    // An exception escaping a thread would take the whole game down.
    private void Run()
    {
        try { AcceptLoop(); }
        catch (Exception e) { Plugin.Error($"listener stopped: {e}"); }
    }

    private void AcceptLoop()
    {
        while (!_stopped)
        {
            TcpClient client;
            try
            {
                client = _listener.AcceptTcpClient();
            }
            catch (Exception) when (_stopped)
            {
                return;
            }
            catch (Exception e)
            {
                Plugin.Error($"accept failed: {e.Message}");
                Thread.Sleep(1000);
                continue;
            }

            _client = client;
            try
            {
                Serve(client);
            }
            catch (Exception e) when (e is IOException or SocketException or ObjectDisposedException)
            {
                // client went away
            }
            catch (Exception e)
            {
                Plugin.Error($"connection failed: {e}");
            }
            finally
            {
                _client = null;
                client.Dispose();
            }
        }
    }

    private void Serve(TcpClient client)
    {
        client.NoDelay = true;
        using var stream = client.GetStream();
        using var reader = new StreamReader(stream, Utf8, false, 4096, leaveOpen: true);
        using var writer = new StreamWriter(stream, Utf8, 4096, leaveOpen: true) { NewLine = "\n", AutoFlush = true };

        Plugin.Info("client connected.");

        var first = true;
        while (!_stopped)
        {
            var line = ReadLine(reader, MaxLine);
            if (line is null) break;
            if (line.Length == 0) continue;
            // A web page can make the browser send an HTTP request here with a JSON line in its body.
            // HTTP always starts with a request line that is not JSON, so such a connection is dropped
            // before its body is read.
            if (first && !line.TrimStart().StartsWith('{'))
            {
                Plugin.Info("dropped a connection whose first line is not a JSON object (HTTP?).");
                return;
            }
            first = false;
            writer.WriteLine(Handle(line).ToJsonString());
        }
        Plugin.Info("client disconnected.");
    }

    /// <summary>One line, without the terminator; null at end of stream. Longer lines close the connection.</summary>
    private static string? ReadLine(StreamReader reader, int max)
    {
        var sb = new StringBuilder();
        while (true)
        {
            var c = reader.Read();
            if (c < 0) return sb.Length > 0 ? sb.ToString() : null;
            if (c == '\n') return sb.ToString().TrimEnd('\r');
            if (sb.Length >= max) throw new IOException($"line longer than {max} chars");
            sb.Append((char)c);
        }
    }

    private JsonObject Handle(string line)
    {
        JsonNode? id = null;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var req = doc.RootElement;
            if (req.ValueKind != JsonValueKind.Object) throw new ArgumentException("a request must be a JSON object");
            if (req.TryGetProperty("id", out var idJson) && idJson.ValueKind == JsonValueKind.Number) id = JsonValue.Create(idJson.GetInt64());
            var op = req.TryGetProperty("op", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString()! : "";
            var timeout = Timeout(req);
            return new JsonObject { ["id"] = id, ["ok"] = true, ["result"] = Dispatch(op, req, timeout) };
        }
        catch (Exception e)
        {
            return new JsonObject
            {
                ["id"] = id?.DeepClone(),
                ["ok"] = false,
                ["error"] = $"{e.GetType().FullName}: {e.Message}",
                ["stack"] = e.StackTrace ?? "",
            };
        }
    }

    private JsonNode? Dispatch(string op, JsonElement req, int timeoutMs)
    {
        switch (op)
        {
            case "ping":
                return GameVersion();
            case "log_tail":
                return LogTail.Read(req.TryGetProperty("lines", out var n) && n.ValueKind == JsonValueKind.Number ? n.GetInt32() : 50);
            case "await":
                return Await(req, timeoutMs);
        }

        Func<JsonElement, JsonNode?> work = op switch
        {
            "find_types" => _reflector.FindTypes,
            "members" => _reflector.Members,
            "get" => _reflector.Get,
            "set" => _reflector.Set,
            "invoke" => _reflector.Invoke,
            "new" => _reflector.New,
            "release" => _reflector.Release,
            "release_all" => _ => _reflector.ReleaseAll(),
            _ => throw new NotSupportedException($"unknown op \"{op}\""),
        };
        // The request document is disposed after this returns; clone what the game thread reads.
        var copy = req.Clone();
        return (JsonNode?)GameThread.Run(() => work(copy), timeoutMs);
    }

    /// <summary>Starts the await on the game thread, then waits here, so the game is never blocked.</summary>
    private JsonNode? Await(JsonElement req, int timeoutMs)
    {
        var clock = Stopwatch.StartNew();
        var copy = req.Clone();
        var started = GameThread.Run(() => _reflector.StartAwait(copy), timeoutMs);
        if (started is not Task<JsonNode?> pending) return (JsonNode?)started;

        var left = (int)Math.Max(1, timeoutMs - clock.ElapsedMilliseconds);
        try
        {
            if (!pending.Wait(left))
                throw new TimeoutException($"the awaited task did not complete within {timeoutMs} ms");
        }
        catch (AggregateException e) when (e.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e.InnerException);
        }
        return pending.Result;
    }

    private static int Timeout(JsonElement req) =>
        req.TryGetProperty("timeout_ms", out var t) && t.ValueKind == JsonValueKind.Number && t.TryGetInt32(out var ms) && ms > 0
            ? Math.Min(ms, MaxTimeoutMs)
            : DefaultTimeoutMs;

    /// <summary>Product version of Game2.Game.dll (falls back to VRage.Core.dll), e.g. "4.1.1.97".</summary>
    private static string GameVersion()
    {
        var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "Game2.Game")
            ?? typeof(Keen.VRage.Core.VRageCore).Assembly;
        var location = assembly.Location;
        var version = string.IsNullOrEmpty(location) ? null : FileVersionInfo.GetVersionInfo(location).ProductVersion;
        return version ?? assembly.GetName().Version?.ToString() ?? "unknown";
    }

    public void Dispose()
    {
        _stopped = true;
        try { _listener.Stop(); } catch (Exception) { /* already stopped */ }
        try { _client?.Dispose(); } catch (Exception) { /* already closed */ }
    }
}
