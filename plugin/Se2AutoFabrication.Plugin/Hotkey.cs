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
// InputDeviceManager.OnBeforeProcessInput). No method patching. On a rising edge it reads what the
// player is doing, on the engine update queue, and Core's HotkeyFlow decides, in two steps on one key:
//   1. MEMORIZE what to build: the projection whose ghost blocks the player aims at
//      (AimedProjectionReader), else the blueprint held for placement (HeldBlueprintReader), else the
//      one selected in the terminal blueprint tab (BlueprintScreenReader). Only a reference is kept.
//   2. FABRICATE: aiming at a real grid or a production block of theirs, what the memorized target
//      lacks now is queued on that grid and the grids connected to it (FabricationService).
// Ctrl+F10, with something memorized and aiming at a ship of theirs, moves what the memorized target
// needs now, minus what the ship holds, from the inventories the ship reaches by conveyor into the ship
// (GameShipTransfer).
// The memory outlives a fabrication or a move and is forgotten when the session changes.
internal static class Hotkey
{
    private static bool _wasPressed;
    private static bool _wasTransferPressed;
    private static int _busy;

    // Engine thread only (Start runs on the update queue, and every continuation is queued back there).
    private static readonly HotkeyFlow<Session, BuildTarget, AimedGrid> Flow = new(target => target.Name);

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
            //   KeyboardInputs.F9 / KeyboardInputs.F10 / KeyboardInputs.Control (static DigitalInput);
            //   bool DigitalInput.IsActive(IInputDevice).
            var keyboard = devices.Keyboard;
            if (keyboard is null) return;

            var control = KeyboardInputs.Control.IsActive(keyboard);
            var pressed = control && KeyboardInputs.F9.IsActive(keyboard);
            if (pressed && !_wasPressed && Interlocked.Exchange(ref _busy, 1) == 0)
                OnEngine(Start);
            _wasPressed = pressed;

            var transfer = control && KeyboardInputs.F10.IsActive(keyboard);
            if (transfer && !_wasTransferPressed && Interlocked.Exchange(ref _busy, 1) == 0)
                OnEngine(StartTransfer);
            _wasTransferPressed = transfer;
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] hotkey failed: {e}");
        }
    }

    private static void Start()
    {
        var handedOff = false;
        try
        {
            // VERIFIED-SIGNATURE (game 4.1.1.97): static T GameEntityExtensions.TryGet<T>(this Session).
            // UNVERIFIED: only the client session has SessionInGameUISessionComponent (CometWorks template).
            var client = GameSessions.FindClient();
            var ui = client?.TryGet<SessionInGameUISessionComponent>();
            Flow.Observe(client);
            if (client is null || ui is null) return;

            // VERIFIED-SIGNATURE (game 4.1.1.97): IObservableDisposable
            //   SessionInGameUISessionComponent.DisplayNotification(NotificationViewModel);
            //   NotificationViewModel(string title, string content, TimeSpan? timeout, ResourceHandle<GUIAsset>? icon).
            // UNVERIFIED: safe to call from whatever thread an awaited game task resumes on; every
            //   game-state call after an await is therefore moved back onto the engine update queue.
            var notifier = new GameNotifier(msg => OnEngine(() => ui.DisplayNotification(
                new NotificationViewModel(Plugin.Name, msg, TimeSpan.FromSeconds(8), null))));

            var server = GameSessions.FindServer();
            if (server is null)
            {
                notifier.Info("No local server session (multiplayer client?); nothing memorized or queued.");
                return;
            }

            // Read on the engine thread, before any await, while the tool and the screen are as the player left them.
            var context = new HotkeyContext<BuildTarget, AimedGrid>(
                Safely("aimed projection", () => AimedProjectionReader.Read(client, server)),
                Safely("held blueprint", () => HeldBlueprintReader.Read(client)),
                Safely("selected blueprint", () => BlueprintScreenReader.Read().Selection),
                Safely("aimed grid", () => AimedGridReader.Read(client, server)));
            var decision = Flow.Press(client, context);
            switch (decision.Step)
            {
                case HotkeyStep.Memorize:
                    handedOff = true;
                    _ = MemorizeAsync(client, server, decision.Target!, notifier);
                    break;
                case HotkeyStep.Fabricate:
                    handedOff = true;
                    _ = FabricateAsync(client, server, decision.Target!, decision.Grid!, notifier);
                    break;
                default:
                    notifier.Info(decision.Message ?? HotkeyMessages.HowToStart);
                    break;
            }
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] hotkey start failed: {e}");
        }
        finally
        {
            if (!handedOff) Interlocked.Exchange(ref _busy, 0);
        }
    }

    /// <summary>Ctrl+F10: moves what the memorized target needs into the aimed ship.</summary>
    private static void StartTransfer()
    {
        var handedOff = false;
        try
        {
            // VERIFIED-SIGNATURE (game 4.1.1.97): as in Start.
            var client = GameSessions.FindClient();
            var ui = client?.TryGet<SessionInGameUISessionComponent>();
            Flow.Observe(client);
            if (client is null || ui is null) return;
            var notifier = new GameNotifier(msg => OnEngine(() => ui.DisplayNotification(
                new NotificationViewModel(Plugin.Name, msg, TimeSpan.FromSeconds(8), null))));

            var server = GameSessions.FindServer();
            if (server is null)
            {
                notifier.Info("No local server session (multiplayer client?); nothing moved.");
                return;
            }

            var decision = Flow.PressTransfer(client, Safely("aimed grid", () => AimedGridReader.Read(client, server)));
            if (decision.Step == HotkeyStep.Transfer)
            {
                handedOff = true;
                _ = TransferAsync(client, server, decision.Target!, decision.Grid!, notifier);
            }
            else
            {
                notifier.Info(decision.Message ?? HotkeyMessages.NothingMemorizedToMove);
            }
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] transfer start failed: {e}");
        }
        finally
        {
            if (!handedOff) Interlocked.Exchange(ref _busy, 0);
        }
    }

    /// <summary>A read that failed is logged and counts as nothing, so the other readings still apply.</summary>
    private static T? Safely<T>(string what, Func<T?> read) where T : class
    {
        try
        {
            return read();
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] {what} read failed: {e}");
            return null;
        }
    }

    /// <summary>Tells the player a step failed, so a failure is never silent; the full trace is in the log.</summary>
    private static void ShowError(INotifier notifier, string what, Exception e)
    {
        try
        {
            notifier.Info($"Could not {what}: {e.GetType().Name}: {e.Message} (details in the game log).");
        }
        catch (Exception shown)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] could not show the error: {shown}");
        }
    }

    /// <summary>Step 1: says what was memorized and how many components it needs (its full cost, before any stock).</summary>
    private static async Task MemorizeAsync(Session client, Session server, MemorizedTarget<BuildTarget> target, INotifier notifier)
    {
        try
        {
            var blueprint = await ReadAsync(client, server, target, notifier);
            if (blueprint is null) return;
            await OnEngineAsync(() =>
            {
                var needed = Needed(blueprint);
                if (needed is null)
                {
                    Flow.Forget(target);
                    notifier.Info($"Cannot read '{blueprint.Name}'; nothing memorized.");
                    return;
                }
                notifier.Info(HotkeyMessages.Memorized(blueprint.Name, target.Kind, needed.Values.Sum(v => (long)v)));
            });
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] memorize failed: {e}");
            ShowError(notifier, "memorize", e);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    /// <summary>Step 2: recomputes what the memorized target lacks now and queues it where the player aims.</summary>
    private static async Task FabricateAsync(
        Session client, Session server, MemorizedTarget<BuildTarget> target, AimedGrid aimed, INotifier notifier)
    {
        try
        {
            var blueprint = await ReadAsync(client, server, target, notifier);
            if (blueprint is null) return;
            await OnEngineAsync(() => new FabricationService(
                GameConverterLocator.Name(aimed.Grid), blueprint, new GameBlockCatalog(), new GameItemCatalog(),
                new GameConverterLocator(client, server, aimed), notifier).Run());
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] fabricate failed: {e}");
            ShowError(notifier, "fabricate", e);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    /// <summary>Recomputes what the memorized target needs now and moves it, minus what the ship holds, into the aimed ship.</summary>
    private static async Task TransferAsync(
        Session client, Session server, MemorizedTarget<BuildTarget> target, AimedGrid aimed, INotifier notifier)
    {
        try
        {
            var blueprint = await ReadAsync(client, server, target, notifier);
            if (blueprint is null) return;
            await OnEngineAsync(() =>
            {
                var needed = Needed(blueprint);
                notifier.Info(needed is null
                    ? $"Cannot read '{blueprint.Name}'; nothing moved."
                    : GameShipTransfer.Run(client, server, aimed.Grid, blueprint.Name, needed));
            });
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] transfer failed: {e}");
            ShowError(notifier, "move components", e);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    /// <summary>
    /// The memorized target read now: a projection's blocks it still lacks (on the engine thread), or a
    /// blueprint's blocks (loaded through the blueprint system). Null, with the player told why, when it
    /// cannot be read; a projection that is gone or finished is then forgotten.
    /// </summary>
    private static async Task<LoadedBlueprint?> ReadAsync(
        Session client, Session server, MemorizedTarget<BuildTarget> target, INotifier notifier)
    {
        switch (target.Target)
        {
            case ProjectionTarget projection:
                return await OnEngineAsync(() =>
                {
                    var unbuilt = AimedProjectionReader.Unbuilt(projection, server);
                    if (unbuilt is null || unbuilt.Count == 0)
                    {
                        Flow.Forget(target);
                        notifier.Info(unbuilt is null
                            ? HotkeyMessages.ProjectionGone(projection.Name)
                            : HotkeyMessages.ProjectionFinished(projection.Name));
                        return null;
                    }
                    return new LoadedBlueprint(projection.Name, unbuilt);
                });
            case BlueprintCandidate candidate:
                var blueprints = await OnEngineAsync(() => GameBlueprints.Find(client));
                if (blueprints is null)
                {
                    notifier.Info("Blueprint system not found; nothing done.");
                    return null;
                }
                var loaded = await candidate.LoadAsync(blueprints);
                if (loaded is null)
                {
                    Flow.Forget(target);
                    notifier.Info($"Blueprint '{candidate.Name}' could not be read; forgotten.");
                }
                return loaded;
            default:
                return null;
        }
    }

    /// <summary>Item id to amount the blueprint needs, before any stock; null when a block is unknown. Engine thread.</summary>
    private static Dictionary<string, int>? Needed(LoadedBlueprint blueprint)
    {
        var counts = blueprint.CountBlocks() ?? new Dictionary<string, int>();
        try
        {
            return RemainingWork.Needed(counts, new GameBlockCatalog().GetBlockCosts(counts.Keys), blueprint.Unfinished() ?? []);
        }
        catch (KeyNotFoundException e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] {e.Message}");
            return null;
        }
    }

    // VERIFIED-SIGNATURE (game 4.1.1.97): ContinuationQueue VRageCore.UpdateQueue,
    //   void ContinuationQueue.Enqueue(Action). Keen's plugin template uses it for engine-thread work.
    private static void OnEngine(Action action) => Singleton<VRageCore>.Instance.UpdateQueue.Enqueue(action);

    /// <summary>Runs <paramref name="work"/> on the engine update queue and waits for it.</summary>
    private static Task OnEngineAsync(Action work) => OnEngineAsync<object?>(() =>
    {
        work();
        return null;
    });

    private static Task<T> OnEngineAsync<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        OnEngine(() =>
        {
            try
            {
                done.SetResult(work());
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        });
        return done.Task;
    }
}
