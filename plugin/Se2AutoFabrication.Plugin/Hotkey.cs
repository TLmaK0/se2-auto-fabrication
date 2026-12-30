using Keen.Game2.Client.GameSystems.Blueprints;
using Keen.Game2.Client.UI.InGame;
using Keen.Game2.Client.UI.Shared.SystemNotification;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Core.Input;
using Keen.VRage.Input;
using Keen.VRage.Library.Diagnostics;
using Keen.VRage.Library.Utils;
using Se2AutoFabrication.Core;

namespace Se2AutoFabrication.Plugin;

// Watches Ctrl+F9 through the game's public input event, the way the game's own UI does
// (ControlHintsViewModel / InputCompositionDialogViewModel subscribe to
// InputDeviceManager.OnBeforeProcessInput). No method patching. On a rising edge it reads the
// selected or else the latest local blueprint (client blueprint system), then runs the service on the engine update
// queue against the server session. When the blueprint screen (F10) is open with a blueprint
// selected, that blueprint is used instead of the latest one.
internal static class Hotkey
{
    private static bool _wasPressed;
    private static int _busy;

    /// <summary>Handler for InputDeviceManager.OnBeforeProcessInput. Only reads key state; all game work is queued.</summary>
    // VERIFIED-SIGNATURE (game 4.1.1.97): public event Action<InputDeviceManager>? InputDeviceManager.OnBeforeProcessInput,
    //   raised from InputDeviceManager.ProcessInput, which GameInputProcessorComponent.ProcessInput (a
    //   [FrameUpdateSystem.VRageInputJob] job) calls once per frame.
    // UNVERIFIED: the thread the job runs on, so nothing here touches game state.
    public static void OnBeforeProcessInput(InputDeviceManager devices)
    {
        try
        {
            // VERIFIED-SIGNATURE (game 4.1.1.97): IInputDevice? InputDeviceManager.Keyboard;
            //   KeyboardInputs.F9 / KeyboardInputs.Control (static DigitalInput);
            //   bool DigitalInput.IsActive(IInputDevice).
            var keyboard = devices.Keyboard;
            if (keyboard is null) return;

            var pressed = KeyboardInputs.F9.IsActive(keyboard) && KeyboardInputs.Control.IsActive(keyboard);
            if (pressed && !_wasPressed && Interlocked.Exchange(ref _busy, 1) == 0)
                OnEngine(Start);
            _wasPressed = pressed;
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] hotkey failed: {e}");
        }
    }

    private static void Start()
    {
        try
        {
            // VERIFIED-SIGNATURE (game 4.1.1.97): static T GameEntityExtensions.TryGet<T>(this Session).
            // UNVERIFIED: only the client session has SessionInGameUISessionComponent (CometWorks template).
            var client = GameSessions.FindClient();
            var ui = client?.TryGet<SessionInGameUISessionComponent>();
            if (client is null || ui is null)
            {
                Interlocked.Exchange(ref _busy, 0);
                return;
            }
            // Read on the engine thread, before any await, while the screen is as the player left it.
            var screen = BlueprintScreenReader.Read();
            _ = StartAsync(client, ui, screen);
        }
        catch (Exception e)
        {
            Interlocked.Exchange(ref _busy, 0);
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] hotkey start failed: {e}");
        }
    }

    private static async Task StartAsync(Session client, SessionInGameUISessionComponent ui, BlueprintScreen<Blueprint> screen)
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

            var pick = await BlueprintPick.ChooseAsync(screen, () => GameBlueprints.FindLatestAsync(blueprints));
            if (pick.Blueprint is null)
            {
                notifier.Info(pick.Describe(""));
                return;
            }

            // The label carries the reason, so every message the service shows says which blueprint and why.
            var label = pick.Describe(GameBlueprints.NameOf(pick.Blueprint));
            var blueprint = await GameBlueprints.LoadAsync(pick.Blueprint, blueprints, label);
            if (blueprint is null)
            {
                notifier.Info($"Blueprint {label} could not be read; nothing queued.");
                return;
            }

            OnEngine(() => RunOnce(client, blueprint, notifier));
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
    //   void ContinuationQueue.Enqueue(Action). Keen's plugin template uses it for engine-thread work.
    private static void OnEngine(Action action) => Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(action);

    private static void RunOnce(Session client, IBlueprintSource blueprint, INotifier notifier)
    {
        try
        {
            var server = GameSessions.FindServer();
            if (server is null)
            {
                notifier.Info("No local server session (multiplayer client?); nothing queued.");
                return;
            }

            new FabricationService(blueprint, new GameBlockCatalog(), new GameItemCatalog(), new GameConverterLocator(client, server), notifier).Run();
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] run failed: {e}");
        }
    }
}
