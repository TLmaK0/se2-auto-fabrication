using System.Reflection;
using HarmonyLib;
using Keen.VRage.Core;
using Keen.VRage.Core.Plugins;
using Keen.VRage.Library.Diagnostics;

namespace Se2AutoFabrication.Plugin;

// Entry point, loaded by the game itself: SpaceEngineers2.exe "-plugins:<path>\Se2AutoFabrication.dll".
// Shape from KeenSoftwareHouse/Se2PrototypeHubandSkill templates/Plugin.cs (MIT).
// VERIFIED-SIGNATURE (game 4.1.1.97): interface Keen.VRage.Core.Plugins.IPlugin (VRage.Core.dll) and
//   class PluginHost. UNVERIFIED: the loader instantiates every public IPlugin with a (PluginHost)
//   constructor, also in the bootstrapper process the game relaunches from (Keen's skill).
public class Plugin : IPlugin, IDisposable
{
    public const string Name = "Se2AutoFabrication";

    private readonly Timer _timer;
    private int _patched;

    public Plugin(PluginHost host)
    {
        _ = host;
        // Keep the constructor tiny: the engine does not exist yet. Patch once it does.
        _timer = new Timer(_ => TryPatch(), null, TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(1));
    }

    private void TryPatch()
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): static bool ManualSingleton<VRageCore>.HasValue.
        if (!VRageCore.HasValue || Interlocked.Exchange(ref _patched, 1) == 1) return;
        try
        {
            new Harmony(Name).PatchAll(Assembly.GetExecutingAssembly());
            Log.Default.WriteLine($"[{Name}] Loaded. Hotkey: Ctrl+F9.");
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Name}] patching failed: {e}");
        }
        _timer.Change(Timeout.Infinite, Timeout.Infinite);
    }

    public void Dispose() => _timer.Dispose();
}
