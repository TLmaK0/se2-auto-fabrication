using HarmonyLib;
using Keen.Game2.Client.UI.InGame;
using Keen.Game2.Client.UI.Shared.SystemNotification;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Input;
using Keen.VRage.Input;
using Keen.VRage.Library.Diagnostics;

namespace Se2AutoFabrication.Plugin;

// Polls a fixed key once per frame on the client session and runs the service on a rising edge.
// Pattern copied in shape from the template's KeybindTestPatch (MIT):
//   https://github.com/CometWorks/client2-plugin-template/blob/main/ClientPlugin/Patches/KeybindTestPatch.cs
// The template read that file as working; nothing here was compiled.
[HarmonyPatch(typeof(Session))]
public static class HotkeyPatch
{
    private static bool _wasPressed;

    [HarmonyPostfix]
    [HarmonyPatch(nameof(Session.Update), typeof(bool))] // UNVERIFIED: signature, taken from the template.
    public static void UpdatePostfix(Session __instance)
    {
        try
        {
            var ui = __instance.TryGet<SessionInGameUISessionComponent>(); // UNVERIFIED: template usage only.
            if (ui is null) return; // client session only

            var keyboard = __instance.TryGet<IInputManager>()?.Keyboard; // UNVERIFIED: template usage only.
            if (keyboard is null) return;

            // UNVERIFIED: KeyboardInputs.F9 exists. The template shows only Control/Alt/Shift and a
            // DigitalInput(vk, GenericDeviceClass.Keyboard) built from a virtual-key code.
            // 0x78 is the Windows virtual-key code for F9.
            var pressed = new DigitalInput(0x78, GenericDeviceClass.Keyboard).IsActive(keyboard)
                          && KeyboardInputs.Control.IsActive(keyboard);

            if (pressed && !_wasPressed)
            {
                var service = new FabricationService(
                    new GameGridReader(grid: new object()), // UNVERIFIED: how to obtain the player's grid.
                    new GameAssemblerLocator(),
                    new GameNotifier(msg => ui.DisplayNotification(
                        new NotificationViewModel(Plugin.Name, msg, TimeSpan.FromSeconds(6)))));
                service.Run();
            }
            _wasPressed = pressed;
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] hotkey failed: {e}");
        }
    }
}
