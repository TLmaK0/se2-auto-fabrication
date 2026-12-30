using Keen.Game2.Client.GameSystems.Blueprints;
using Keen.Game2.Client.UI.Library;
using Keen.Game2.Client.UI.TerminalScreen;
using Keen.Game2.Client.UI.TerminalScreen.Blueprint;
using Keen.Game2.Simulation.RuntimeSystems.CoreScenes;
using Keen.VRage.Core;
using Keen.VRage.Library.Utils;
using Se2AutoFabrication.Core;

namespace Se2AutoFabrication.Plugin;

// Reads which blueprint the player has selected in the blueprint screen (F10 opens the terminal on
// its blueprints tab). Read-only: it only reads public properties, and never forces a lazily built
// sub-screen into existence. Markers as in GameAdapter.cs.
internal static class BlueprintScreenReader
{
    /// <summary>What the blueprint screen shows right now. Engine thread.</summary>
    public static BlueprintScreen<BlueprintCandidate> Read()
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): public ScreenViewModel? SharedUIComponent.TryGetTopScreenNeedingInput(),
        //   the view model of the top active screen whose NeedsGeneralUIInput is true (the default for a
        //   ScreenViewModel; TerminalScreenViewModel does not change it). Seen live: it returned the
        //   RespawnScreenViewModel while the respawn screen was up.
        // Not TryGetActiveScreenOfType<TerminalScreen>(): it raises a game assertion (Assert.False, with
        //   the live handler a Windows Forms DiagnosticHandler) whenever no terminal is open.
        // UNVERIFIED (live): the terminal is the top input screen while it is open (no terminal was open
        //   when this was checked). If another input screen sits over it, the selection is not read and the
        //   next source is used, which the toast then says.
        if (FindSharedUi()?.TryGetTopScreenNeedingInput() is not TerminalScreenViewModel terminal)
            return BlueprintScreen.NotOpen<BlueprintCandidate>();

        // VERIFIED-SIGNATURE (game 4.1.1.97): TerminalSubScreen? TerminalScreenViewModel.SelectedSubScreen;
        //   object? TerminalSubScreen.CachedContent (Content without building it); the blueprints sub-screen's
        //   content is a TerminalBlueprintsScreenViewModel (TerminalScreenViewModel.BuildScreenTree).
        if (terminal.SelectedSubScreen?.CachedContent is not TerminalBlueprintsScreenViewModel blueprints)
            return BlueprintScreen.NotOpen<BlueprintCandidate>();

        // VERIFIED-SIGNATURE (game 4.1.1.97): BlueprintViewModel? BlueprintScreenViewModel.SelectedBlueprint;
        //   Blueprint BlueprintViewModel.Model. The game's own "place blueprint" action reads the same pair
        //   (TerminalBlueprintsScreenViewModel.PlaceBlueprint).
        return BlueprintScreen.Selected(BlueprintCandidate.Of(blueprints.SelectedBlueprint?.Model));
    }

    private static SharedUIComponent? FindSharedUi()
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): class SharedUIComponent : CoreSceneComponent; GameCoreScene.Entities
        //   (List<Entity>), Entity.Components (ImmutableArray<Component>). Seen live on the core scene's
        //   "Game Client Services" entity.
        if (Singleton<VRageCore>.Instance.Engine?.Scene?.UserObject is not GameCoreScene core) return null;
        foreach (var entity in core.Entities)
            foreach (var component in entity.Components)
                if (component is SharedUIComponent found)
                    return found;
        return null;
    }
}
