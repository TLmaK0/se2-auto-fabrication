using Keen.Game2.Client.GameSystems.BlockPlacement.BlockPlacer;
using Keen.Game2.Client.GameSystems.BlockPlacement.ToolbarHandlers;
using Keen.Game2.Client.GameSystems.Blueprints;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.Blueprints;
using Keen.Game2.Simulation.GameSystems.Toolbars;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Library.Mathematics;
using Se2AutoFabrication.Core;

namespace Se2AutoFabrication.Plugin;

/// <summary>
/// For a projection: the grid it is attached to (null when free), whose production blocks are used
/// first, and the aimed point on it, from which the nearest owned grid is looked for otherwise.
/// </summary>
internal sealed record ProductionHint(CubeGridComponent? Parent, Vector3D Point);

/// <summary>A blueprint Ctrl+F9 may fabricate, read into block counts only once it is chosen.</summary>
internal abstract class BlueprintCandidate
{
    /// <summary>
    /// Reads the blocks. <paramref name="describe"/> turns the name the player sees into the label
    /// every message uses (it says why this blueprint was chosen). Blueprint is null when it cannot be read.
    /// </summary>
    public abstract Task<(string Label, LoadedBlueprint? Blueprint)> LoadAsync(IBlueprints blueprints, Func<string, string> describe);

    /// <summary>A saved blueprint: selected in the blueprint screen, or held for placement now or earlier.</summary>
    public static BlueprintCandidate? Of(Blueprint? blueprint) => blueprint is null ? null : new Stored(blueprint);

    /// <summary>A saved blueprint known only by id (a blueprint toolbar tile), looked up once chosen.</summary>
    public static BlueprintCandidate ById(BlueprintId id) => new ByIdCandidate(id);

    /// <summary>A held grid with no saved blueprint behind it (a copied grid), its blocks already counted.</summary>
    public static BlueprintCandidate Counted(string name, IReadOnlyDictionary<string, int> counts) => new CountedCandidate(name, counts);

    /// <summary>
    /// A placed blueprint, already read: its unbuilt block counts and its unfinished blocks, so only
    /// what it still lacks is fabricated.
    /// </summary>
    public static BlueprintCandidate Placed(
        string label, IReadOnlyDictionary<string, int> unbuilt, IReadOnlyList<UnfinishedBlock> unfinished, ProductionHint hint) =>
        new PlacedCandidate(label, unbuilt, unfinished, hint);

    /// <summary>Where the production blocks should come from for this blueprint; null to use the player's grids.</summary>
    public virtual ProductionHint? Production => null;

    private sealed class Stored(Blueprint blueprint) : BlueprintCandidate
    {
        public override async Task<(string, LoadedBlueprint?)> LoadAsync(IBlueprints blueprints, Func<string, string> describe)
        {
            var label = describe(GameBlueprints.NameOf(blueprint));
            return (label, await GameBlueprints.LoadAsync(blueprint, blueprints, label));
        }
    }

    private sealed class ByIdCandidate(BlueprintId id) : BlueprintCandidate
    {
        public override async Task<(string, LoadedBlueprint?)> LoadAsync(IBlueprints blueprints, Func<string, string> describe)
        {
            // VERIFIED-SIGNATURE (game 4.1.1.97): Keen Task<Blueprint> IBlueprints.TryLoadAsync(BlueprintId id, object lifetime),
            //   called the same way by the game's GridPastingToolComponent.HandleBlueprintToolbarTile. Lifetime
            //   as in GameBlueprints.LoadAsync.
            var blueprint = await blueprints.TryLoadAsync(id, blueprints);
            if (blueprint is null) return (describe(id.ToString()), null);
            return await new Stored(blueprint).LoadAsync(blueprints, describe);
        }
    }

    private sealed class CountedCandidate(string name, IReadOnlyDictionary<string, int> counts) : BlueprintCandidate
    {
        public override Task<(string, LoadedBlueprint?)> LoadAsync(IBlueprints blueprints, Func<string, string> describe)
        {
            var label = describe(name);
            return Task.FromResult<(string, LoadedBlueprint?)>((label, new LoadedBlueprint(label, counts)));
        }
    }

    private sealed class PlacedCandidate(
        string label0, IReadOnlyDictionary<string, int> unbuilt, IReadOnlyList<UnfinishedBlock> unfinished, ProductionHint hint)
        : BlueprintCandidate
    {
        public override ProductionHint? Production => hint;

        public override Task<(string, LoadedBlueprint?)> LoadAsync(IBlueprints blueprints, Func<string, string> describe)
        {
            var label = describe(label0);
            return Task.FromResult<(string, LoadedBlueprint?)>((label, new LoadedBlueprint(label, unbuilt, unfinished)));
        }
    }
}

// Reads which blueprint the player is holding in the grid pasting (placement) tool: after "place"
// in the blueprint screen, after a blueprint toolbar tile, or after copying a grid. Read-only: it
// only reads public properties and calls one public lookup that changes nothing. Markers as in
// GameAdapter.cs.
internal static class HeldBlueprintReader
{
    /// <summary>
    /// What the grid pasting tool holds right now, or null when it holds nothing. Engine thread.
    /// A held copied grid (no saved blueprint behind it) is counted here, while it is still held.
    /// </summary>
    public static BlueprintCandidate? Read(Session client)
    {
        var prefab = ActivePrefab(client);
        if (prefab is null) return null;
        return SavedBlueprint(prefab)
            ?? (prefab.Bundle?.Bundle is { } bundle ? BlueprintCandidate.Counted("copied grid", GameBlueprints.CountBlocks(bundle)) : null);
    }

    /// <summary>
    /// The saved blueprint held right now, as an identity only (the Blueprint, or a tile's BlueprintId):
    /// nothing is loaded or counted, so it is cheap enough to sample. Null when nothing is held, or
    /// when a copied grid with no saved blueprint behind it is held. Engine thread.
    /// </summary>
    public static BlueprintCandidate? ReadSaved(Session client) =>
        ActivePrefab(client) is { } prefab ? SavedBlueprint(prefab) : null;

    private static ActiveBundleData? ActivePrefab(Session client)
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): static T GameEntityExtensions.TryGet<T>(this Session);
        //   public ToolbarInputHandlerComponent? ClientPlayersSessionComponent.TryGetActiveToolbarHandler()
        //   (a plain lookup over LocalPlayerController.IterateInputHandlerEntities(); the blueprint screen's
        //   own "place" and screenshot actions use it). Seen live: it returned the handler on the
        //   character's "CharacterCompositeInputAdapter" entity.
        var toolbar = client.TryGet<ClientPlayersSessionComponent>()?.TryGetActiveToolbarHandler();

        // VERIFIED-SIGNATURE (game 4.1.1.97): Entity Component.Entity; T? Entity.TryGet<T>().
        //   ToolbarInputHandlerComponent receives its copy-paste handler as a [Component] dependency of the
        //   same entity. Seen live: GridPastingToolbarHandlerComponent is on that entity.
        var handler = toolbar?.Entity.TryGet<GridPastingToolbarHandlerComponent>();

        // VERIFIED-SIGNATURE (game 4.1.1.97): bool GridPastingToolbarHandlerComponent.IsActive;
        //   Entity? GridPastingToolbarHandlerComponent.Tool (the spawned tool, carrying GridPastingToolComponent,
        //   as its private GetGridPasteTool reads it). Seen live with nothing held: IsActive false, Tool null.
        if (handler is null || !handler.IsActive || handler.Tool is not { } tool) return null;

        // VERIFIED-SIGNATURE (game 4.1.1.97): ActiveBundleData? BlockPlacerEntityComponent.ActivePrefab
        //   (GridPastingToolComponent derives from it); readonly fields ActiveBundleData.PrefabOrigin
        //   (IPrefabOrigin?) and ActiveBundleData.Bundle (BlockPlacerEntityBundle); EntityBundle
        //   BlockPlacerEntityBundle.Bundle. The game's TryCaptureBlueprint tests the same ActivePrefab.
        // UNVERIFIED (live): nothing was held when this was written, so the values below were not seen.
        return tool.TryGet<GridPastingToolComponent>()?.ActivePrefab;
    }

    private static BlueprintCandidate? SavedBlueprint(ActiveBundleData prefab)
    {
        // The origin, as GridPastingToolComponent.LogPasteInfo reads it: class Blueprint : IPrefabOrigin
        //   (the blueprint screen's PlaceBlueprint passes the Blueprint itself to PasteGrid; the owner's
        //   log showed "[Paste] blueprint Grid"), or a BlueprintToolbarTile (BlueprintId BlueprintId).
        //   Anything else is a copied or cut grid, or the clipboard, with no blueprint behind it.
        return prefab.PrefabOrigin switch
        {
            Blueprint blueprint => BlueprintCandidate.Of(blueprint),
            BlueprintToolbarTile tile => BlueprintCandidate.ById(tile.BlueprintId),
            _ => null,
        };
    }
}
