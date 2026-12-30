using Keen.Game2.Client.GameSystems.BlockPlacement.BlockPlacer;
using Keen.Game2.Client.GameSystems.BlockPlacement.ToolbarHandlers;
using Keen.Game2.Client.GameSystems.Blueprints;
using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.BlockPlacement.Projections;
using Keen.Game2.Simulation.GameSystems.Blueprints;
using Keen.Game2.Simulation.GameSystems.Toolbars;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Se2AutoFabrication.Core;

namespace Se2AutoFabrication.Plugin;

/// <summary>
/// What Ctrl+F9 can memorize: a reference to a projection or to a blueprint, never a snapshot of
/// its cost. <see cref="Name"/> is what the player sees.
/// </summary>
internal abstract class BuildTarget
{
    public abstract string Name { get; }
}

/// <summary>
/// A placed blueprint: the projection entity's source component. What it still lacks is read from it
/// on every press (<see cref="AimedProjectionReader.Unbuilt"/>).
/// </summary>
internal sealed class ProjectionTarget(ProjectionSourceComponent source, string name) : BuildTarget
{
    public ProjectionSourceComponent Source => source;

    public override string Name => name;
}

/// <summary>A saved blueprint Ctrl+F9 may memorize, read into block counts only when it is needed.</summary>
internal abstract class BlueprintCandidate : BuildTarget
{
    /// <summary>Reads the blocks, named as the player sees the blueprint. Null when it cannot be read.</summary>
    public abstract Task<LoadedBlueprint?> LoadAsync(IBlueprints blueprints);

    /// <summary>A saved blueprint: selected in the blueprint screen, or held for placement.</summary>
    public static BlueprintCandidate? Of(Blueprint? blueprint) => blueprint is null ? null : new Stored(blueprint);

    /// <summary>A saved blueprint known only by id (a blueprint toolbar tile), looked up when needed.</summary>
    public static BlueprintCandidate ById(BlueprintId id) => new ByIdCandidate(id);

    /// <summary>
    /// A held grid with no saved blueprint behind it (a copied grid): there is nothing to refer to, so
    /// its block counts are kept. Its cost is still computed on every press.
    /// </summary>
    public static BlueprintCandidate Counted(string name, IReadOnlyDictionary<string, int> counts) => new CountedCandidate(name, counts);

    private sealed class Stored(Blueprint blueprint) : BlueprintCandidate
    {
        public override string Name => GameBlueprints.NameOf(blueprint);

        public override Task<LoadedBlueprint?> LoadAsync(IBlueprints blueprints) => GameBlueprints.LoadAsync(blueprint, blueprints, Name);
    }

    private sealed class ByIdCandidate(BlueprintId id) : BlueprintCandidate
    {
        private string? _title;

        public override string Name => _title ?? id.ToString();

        public override async Task<LoadedBlueprint?> LoadAsync(IBlueprints blueprints)
        {
            // VERIFIED-SIGNATURE (game 4.1.1.97): Keen Task<Blueprint> IBlueprints.TryLoadAsync(BlueprintId id, object lifetime),
            //   called the same way by the game's GridPastingToolComponent.HandleBlueprintToolbarTile. Lifetime
            //   as in GameBlueprints.LoadAsync.
            var blueprint = await blueprints.TryLoadAsync(id, blueprints);
            if (blueprint is null) return null;
            _title = GameBlueprints.NameOf(blueprint);
            return await GameBlueprints.LoadAsync(blueprint, blueprints, _title);
        }
    }

    private sealed class CountedCandidate(string name, IReadOnlyDictionary<string, int> counts) : BlueprintCandidate
    {
        public override string Name => name;

        public override Task<LoadedBlueprint?> LoadAsync(IBlueprints blueprints) =>
            Task.FromResult<LoadedBlueprint?>(new LoadedBlueprint(name, counts));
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
