using Keen.VRage.Core;
using Keen.VRage.Core.Plugins;
using Keen.VRage.Library.Diagnostics;

namespace Se2DevBridge;

// DEVELOPMENT ONLY. Entry point, loaded by the game itself: SpaceEngineers2.exe "-plugins:<path>\Se2DevBridge.dll".
// Same shape as plugin/Se2AutoFabrication.Plugin: a tiny constructor and a timer pump that waits for the
// engine. The listener only starts in the process that brings up the engine, so a bootstrapper process
// that also loads plugins never takes the port.
// VERIFIED-SIGNATURE (game 4.1.1.97): PluginHost.Add creates the plugin with
//   Activator.CreateInstance(type, pluginHost), and TryAddFromAssembly takes only the FIRST non-abstract
//   IPlugin type of an assembly, so this must stay the only IPlugin here.
public class Plugin : IPlugin, IDisposable
{
    public const string Name = "Se2DevBridge";
    public const int DefaultPort = 8765;

    private readonly Timer _timer;
    private int _started;
    private Bridge? _bridge;
    private volatile bool _disposed;

    public Plugin(PluginHost host)
    {
        _ = host;
        _timer = new Timer(_ => Pump(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(1));
    }

    private void Pump()
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): static bool ManualSingleton<VRageCore>.HasValue.
        if (_disposed || !VRageCore.HasValue || Interlocked.Exchange(ref _started, 1) == 1) return;
        try
        {
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            var port = ReadPort();
            var bridge = new Bridge(port);
            bridge.Start();
            _bridge = bridge;
            if (_disposed) bridge.Dispose();
            else Info($"DEVELOPMENT ONLY remote reflection listening on 127.0.0.1:{port}, no authentication.");
        }
        catch (Exception e)
        {
            Error($"not started: {e}");
        }
    }

    private static int ReadPort()
    {
        var raw = Environment.GetEnvironmentVariable("SE2DEVBRIDGE_PORT");
        if (string.IsNullOrWhiteSpace(raw)) return DefaultPort;
        if (int.TryParse(raw, out var port) && port is > 0 and < 65536) return port;
        Error($"ignoring invalid SE2DEVBRIDGE_PORT, using {DefaultPort}.");
        return DefaultPort;
    }

    // VERIFIED-SIGNATURE (game 4.1.1.97): Log.Default, Log.WriteLine(string) and
    //   Log.WriteLine(LogSeverity, string), as used by plugin/Se2AutoFabrication.Plugin.
    internal static void Info(string message)
    {
        try { Log.Default.WriteLine($"[{Name}] {message}"); }
        catch { /* logging must never throw into the game */ }
    }

    internal static void Error(string message)
    {
        try { Log.Default.WriteLine(LogSeverity.Error, $"[{Name}] {message}"); }
        catch { /* logging must never throw into the game */ }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        _bridge?.Dispose();
    }
}
