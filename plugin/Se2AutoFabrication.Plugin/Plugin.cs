using System.Reflection;
using HarmonyLib;
using Keen.VRage.Core.Plugins;
using Keen.VRage.Library.Diagnostics;

namespace Se2AutoFabrication.Plugin;

// Entry point. Shape copied from the template's Plugin.cs (MIT), minus the config UI:
//   https://github.com/CometWorks/client2-plugin-template/blob/main/ClientPlugin/Plugin.cs
// UNVERIFIED: IPlugin with a parameterless constructor is what Pulsar loads (template).
public class Plugin : IPlugin
{
    public const string Name = "Se2AutoFabrication";

    public Plugin()
    {
        Log.Default.WriteLine($"[{Name}] Loaded plugin (untested scaffold). Hotkey: Ctrl+F9.");
        new Harmony(Name).PatchAll(Assembly.GetExecutingAssembly());
    }
}
