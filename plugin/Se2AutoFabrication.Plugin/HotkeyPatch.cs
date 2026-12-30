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

// Polls Ctrl+F9 once per frame on the client session. On a rising edge it reads the latest local
// blueprint (client blueprint system), then runs the service on the engine update queue against
// the server session.
// Shape from CometWorks/client2-plugin-template's KeybindTestPatch.cs (MIT).
[HarmonyPatch(typeof(Session))]
public static class HotkeyPatch
{
    private static bool _wasPressed;
    private static int _busy;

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
            if (pressed && !_wasPressed && Interlocked.Exchange(ref _busy, 1) == 0)
                _ = StartAsync(__instance, ui);
            _wasPressed = pressed;
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] hotkey failed: {e}");
        }
    }

    private static async Task StartAsync(Session client, SessionInGameUISessionComponent ui)
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): IObservableDisposable
        //   SessionInGameUISessionComponent.DisplayNotification(NotificationViewModel);
        //   NotificationViewModel(string title, string content, TimeSpan? timeout, ResourceHandle<GUIAsset>? icon).
        // UNVERIFIED: safe to call from whatever thread an awaited game task resumes on; every
        //   game-state call after an await is therefore moved back onto the engine update queue.
        var notifier = new GameNotifier(msg => OnEngine(() => ui.DisplayNotification(
            new NotificationViewModel(Plugin.Name, msg, TimeSpan.FromSeconds(6), null))));
        try
        {
            var blueprints = GameBlueprints.Find(client);
            if (blueprints is null)
            {
                notifier.Info("Blueprint system not found; nothing queued.");
                return;
            }

            var blueprint = await GameBlueprints.LoadLatestAsync(blueprints, client);
            if (blueprint is null)
            {
                notifier.Info("No local blueprint could be read; nothing queued.");
                return;
            }

            OnEngine(() => RunOnce(blueprint, notifier));
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] blueprint load failed: {e}");
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    // VERIFIED-SIGNATURE (game 4.1.1.97): ContinuationQueue VRageCore.UpdateQueue,
    //   void ContinuationQueue.Enqueue(Action).
    private static void OnEngine(Action action) => Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(action);

    private static void RunOnce(IBlueprintSource blueprint, INotifier notifier)
    {
        try
        {
            var server = GameSessions.FindServer();
            if (server is null)
            {
                notifier.Info("No local server session (multiplayer client?); nothing queued.");
                return;
            }

            new FabricationService(blueprint, new GameBlockCatalog(), new GameAssemblerLocator(server), notifier).Run();
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] run failed: {e}");
        }
    }
}
