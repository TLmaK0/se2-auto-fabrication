using HarmonyLib;
using Keen.Game2.Client.UI.InGame;
using Keen.Game2.Client.UI.Shared.SystemNotification;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Input;
using Keen.VRage.Input;
using Keen.VRage.Library.Diagnostics;
using Keen.VRage.Library.Utils;

namespace Se2AutoFabrication.Plugin;

// Polls Ctrl+F9 once per frame on the client session and, on a rising edge, runs the service on
// the engine update queue against the server session.
// Shape from CometWorks/client2-plugin-template's KeybindTestPatch.cs (MIT).
[HarmonyPatch(typeof(Session))]
public static class HotkeyPatch
{
    /// <summary>The blueprint to fabricate. Replaced by the blueprint reader once it exists.</summary>
    public static IBlueprintSource Blueprint { get; set; } = new NoBlueprintSource();

    private static bool _wasPressed;

    // VERIFIED-SIGNATURE (game 4.1.1.97): public void Session.Update(bool doEntityLifetimeUpdates).
    // UNVERIFIED: it runs every frame for both the client and the server session (template).
    [HarmonyPostfix]
    [HarmonyPatch(nameof(Session.Update), typeof(bool))]
    public static void UpdatePostfix(Session __instance)
    {
        try
        {
            // VERIFIED-SIGNATURE (game 4.1.1.97): static T GameEntityExtensions.TryGet<T>(this Session).
            // UNVERIFIED: only the client session has SessionInGameUISessionComponent (template).
            var ui = __instance.TryGet<SessionInGameUISessionComponent>();
            if (ui is null) return;

            // VERIFIED-SIGNATURE (game 4.1.1.97): Keen.VRage.Input.IInputManager.Keyboard (IInputDevice);
            //   KeyboardInputs.F9 / KeyboardInputs.Control (static DigitalInput);
            //   bool DigitalInput.IsActive(IInputDevice).
            // UNVERIFIED: the session carries the input manager (template).
            var keyboard = __instance.TryGet<IInputManager>()?.Keyboard;
            if (keyboard is null) return;

            var pressed = KeyboardInputs.F9.IsActive(keyboard) && KeyboardInputs.Control.IsActive(keyboard);
            if (pressed && !_wasPressed)
            {
                // VERIFIED-SIGNATURE (game 4.1.1.97): ContinuationQueue VRageCore.UpdateQueue,
                //   void ContinuationQueue.Enqueue(Action).
                Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(() => RunOnce(ui));
            }
            _wasPressed = pressed;
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] hotkey failed: {e}");
        }
    }

    private static void RunOnce(SessionInGameUISessionComponent ui)
    {
        try
        {
            // VERIFIED-SIGNATURE (game 4.1.1.97): IObservableDisposable
            //   SessionInGameUISessionComponent.DisplayNotification(NotificationViewModel);
            //   NotificationViewModel(string title, string content, TimeSpan? timeout, ResourceHandle<GUIAsset>? icon).
            var notifier = new GameNotifier(msg => ui.DisplayNotification(
                new NotificationViewModel(Plugin.Name, msg, TimeSpan.FromSeconds(6), null)));

            var server = GameSessions.FindServer();
            if (server is null)
            {
                notifier.Info("No local server session (multiplayer client?); nothing queued.");
                return;
            }

            new FabricationService(Blueprint, new GameBlockCatalog(), new GameAssemblerLocator(server), notifier).Run();
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] run failed: {e}");
        }
    }
}
