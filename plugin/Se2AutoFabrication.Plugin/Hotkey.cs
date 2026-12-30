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
// blueprint to fabricate (client blueprint system), then runs the service on the engine update
// queue against the server session. The blueprint is, in order: the placed, unfinished blueprint whose
// ghost blocks the player aims at (a projection; only what it still lacks is fabricated, see
// AimedProjectionReader), the one held for placement (the
// grid pasting tool), the last one held for placement this session (after placing a blueprint the
// tool holds nothing, so this is the one just placed), the one selected in the open blueprint screen
// (F10). Otherwise nothing is queued. The last held one is remembered by sampling the tool a few
// times a second from the same input event, on the engine thread.
internal static class Hotkey
{
    private const long SampleIntervalMs = 250;

    private static bool _wasPressed;
    private static int _busy;
    private static int _sampleQueued;
    private static readonly SampleThrottle Throttle = new(SampleIntervalMs);

    // Engine thread only (Sample and Start both run on the update queue).
    private static readonly LastHeld<Session, BlueprintCandidate> LastHeld = new();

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
            if (Throttle.Due(Environment.TickCount64) && Interlocked.Exchange(ref _sampleQueued, 1) == 0)
                OnEngine(Sample);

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

    /// <summary>
    /// Engine thread. Remembers the saved blueprint held for placement, if any. Reads an identity
    /// only (no load, no block count), and a session change or unload (no client) forgets it.
    /// </summary>
    private static void Sample()
    {
        try
        {
            var client = GameSessions.FindClient();
            LastHeld.Observe(client, client is null ? null : HeldBlueprintReader.ReadSaved(client));
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] held blueprint sample failed: {e}");
        }
        finally
        {
            Interlocked.Exchange(ref _sampleQueued, 0);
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
            // Read on the engine thread, before any await, while the tool and the screen are as the player left them.
            var aimed = ReadAimed(client);
            var held = HeldBlueprintReader.Read(client);
            var pick = BlueprintPick.Choose(aimed, held, LastHeld.For(client), BlueprintScreenReader.Read());
            _ = StartAsync(client, ui, pick);
        }
        catch (Exception e)
        {
            Interlocked.Exchange(ref _busy, 0);
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] hotkey start failed: {e}");
        }
    }

    /// <summary>The placed blueprint aimed at, or null; a failure is logged and the other sources still apply.</summary>
    private static BlueprintCandidate? ReadAimed(Session client)
    {
        try
        {
            var server = GameSessions.FindServer();
            return server is null ? null : AimedProjectionReader.Read(client, server);
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] aimed projection read failed: {e}");
            return null;
        }
    }

    private static async Task StartAsync(Session client, SessionInGameUISessionComponent ui, BlueprintPick<BlueprintCandidate> pick)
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

            if (pick.Blueprint is null)
            {
                notifier.Info(pick.Describe(""));
                return;
            }

            // The label carries the reason, so every message the service shows says which blueprint and why.
            var (label, blueprint) = await pick.Blueprint.LoadAsync(blueprints, pick.Describe);
            if (blueprint is null)
            {
                notifier.Info($"Blueprint {label} could not be read; nothing queued.");
                return;
            }

            OnEngine(() => RunOnce(client, blueprint, notifier, pick.Blueprint.Production));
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

    private static void RunOnce(Session client, IBlueprintSource blueprint, INotifier notifier, ProductionHint? production)
    {
        try
        {
            var server = GameSessions.FindServer();
            if (server is null)
            {
                notifier.Info("No local server session (multiplayer client?); nothing queued.");
                return;
            }

            new FabricationService(blueprint, new GameBlockCatalog(), new GameItemCatalog(), new GameConverterLocator(client, server, production), notifier).Run();
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] run failed: {e}");
        }
    }
}
