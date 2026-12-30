using Keen.VRage.Core;
using Keen.VRage.Core.Plugins;
using Keen.VRage.Input;
using Keen.VRage.Input.EngineComponents;
using Keen.VRage.Library.Diagnostics;
using Keen.VRage.Library.Utils;

namespace Se2AutoFabrication.Plugin;

// Entry point, loaded by the game itself: SpaceEngineers2.exe "-plugins:<path>\Se2AutoFabrication.dll".
// Shape from KeenSoftwareHouse/Se2PrototypeHubandSkill templates/Plugin.cs (MIT): a timer pump that
// waits for the engine, then does its work on the engine update queue. No method patching.
// VERIFIED-SIGNATURE (game 4.1.1.97): interface Keen.VRage.Core.Plugins.IPlugin (VRage.Core.dll) and
//   class PluginHost. UNVERIFIED: the loader instantiates every public IPlugin with a (PluginHost)
//   constructor, also in the bootstrapper process the game relaunches from (Keen's skill).
public class Plugin : IPlugin, IDisposable
{
    public const string Name = "Se2AutoFabrication";

    private readonly Timer _timer;
    private int _queued;
    private InputDeviceManager? _devices;
    private volatile bool _disposed;

    public Plugin(PluginHost host)
    {
        _ = host;
        // Keep the constructor tiny: the engine does not exist yet. Subscribe once it does.
        _timer = new Timer(_ => Pump(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(1));
    }

    private void Pump()
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): static bool ManualSingleton<VRageCore>.HasValue.
        // Only the process that brings up the engine gets past this check.
        if (_disposed || !VRageCore.HasValue || Interlocked.Exchange(ref _queued, 1) == 1) return;
        try
        {
            Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(Subscribe);
        }
        catch (Exception e)
        {
            Interlocked.Exchange(ref _queued, 0);
            Log.Default.WriteLine(LogSeverity.Error, $"[{Name}] could not queue setup: {e}");
        }
    }

    /// <summary>Engine thread. Subscribes the hotkey to the game's input event, or lets the pump retry.</summary>
    private void Subscribe()
    {
        try
        {
            // VERIFIED-SIGNATURE (game 4.1.1.97): VRageCore.Engine (Entity), Entity.Get<T>(),
            //   InputEngineComponent.DeviceManager (InputDeviceManager), public event
            //   InputDeviceManager.OnBeforeProcessInput (Action<InputDeviceManager>). The game's own
            //   ControlHintsViewModel subscribes with this exact expression.
            var devices = _disposed ? null : Singleton<VRageCore>.Instance.Engine?.Get<InputEngineComponent>()?.DeviceManager;
            if (devices is null)
            {
                Interlocked.Exchange(ref _queued, 0); // not ready yet: try again on the next pump
                return;
            }
            devices.OnBeforeProcessInput += Hotkey.OnBeforeProcessInput;
            _devices = devices;
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
            Log.Default.WriteLine($"[{Name}] Loaded. Hotkey: Ctrl+F9.");
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Name}] setup failed: {e}");
        }
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
        if (_devices is not null) _devices.OnBeforeProcessInput -= Hotkey.OnBeforeProcessInput;
    }
}
