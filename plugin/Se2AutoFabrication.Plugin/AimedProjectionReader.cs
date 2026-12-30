using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.BlockPlacement.Projections;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.Game2.Simulation.WorldObjects.Tools;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.ObjectBuilders;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Memory;
using Se2AutoFabrication.Core;

namespace Se2AutoFabrication.Plugin;

// Reads the placed, unfinished blueprint the player is aiming at, on the server session. Read-only:
// public properties and lookups that change nothing. Markers as in GameAdapter.cs.
//
// A placed blueprint is a projection entity (RootedProjection_ServerComposition) carrying a
// ProjectionSourceComponent. Its ProjectionData bundle holds the blocks not yet built: welding a
// block materializes it into the real grid the projection is attached to (and removes it from the
// projection), where it stays below full build progress until welded up.
internal static class AimedProjectionReader
{
    /// <summary>
    /// The placed blueprint the local player aims at: the projection itself (a ghost block), or a real
    /// grid with at least one projection attached. Null when the player aims at neither. Engine thread.
    /// </summary>
    public static BlueprintCandidate? Read(Session client, Session server)
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): Session.Scene, Scene.IsCurrentThreadDCS() (see GameConverterLocator).
        if (!server.Scene.IsCurrentThreadDCS()) return null;

        // VERIFIED-SIGNATURE (game 4.1.1.97): static T GameEntityExtensions.TryGet<T>(this Session);
        //   GridProjectionsSessionComponent : SessionComponent. Seen live: the server session has it.
        var me = client.TryGet<ClientPlayersSessionComponent>()?.LocalPlayerIdentity;
        var projections = server.TryGet<GridProjectionsSessionComponent>();
        if (me is null || projections is null) return null;

        // As GameConverterLocator.Anchors: the local player's living character on the server session.
        // VERIFIED-SIGNATURE (game 4.1.1.97): Entity InteractedEntityProviderServerComponent.InteractedEntity.
        // Seen live: the character carries it; aiming at a real block it is that block's entity.
        // UNVERIFIED (live): aiming at a ghost block it is the projection entity. Read from the game
        //   assemblies: IntegrityToolComponent (the welder) takes InteractedEntity, tries
        //   TryGet<ProjectionSourceComponent>() on it, and welds CurrentInteraction.ProjectionTargetBlock.
        foreach (var character in server.GetEntitiesOfType<CharacterComponent>())
        {
            if (character is null || !GameConverterLocator.IsOwnedBy(character, me.Value)) continue;
            if (character.TryGet<CharacterLifeComponent>() is { IsAlive: false }) continue;
            var aimed = character.TryGet<InteractedEntityProviderServerComponent>()?.InteractedEntity;
            if (aimed is not null) return FromAimed(aimed, projections);
        }
        return null;
    }

    private static BlueprintCandidate? FromAimed(Entity aimed, GridProjectionsSessionComponent projections)
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): CubeGridComponent? GridProjectionsSessionComponent.TryGetParentGrid(
        //   ProjectionSourceComponent); IEnumerable<GridProjectionAABBComponent> AllProjections(CubeGridComponent);
        //   readonly field ProjectionSourceComponent GridProjectionAABBComponent.Source.
        // Seen live: TryGetParentGrid returns the grid for attached projections and null for free ones;
        //   AllProjections lists the projections attached to a real grid.
        if (aimed.TryGet<ProjectionSourceComponent>() is { } source)
        {
            var parent = projections.TryGetParentGrid(source);
            return Placed(NameOf(source) ?? (parent is null ? null : GameConverterLocator.Name(parent)), [source], parent);
        }

        var grid = aimed.TryGet<CubeGridComponent>() ?? aimed.TryGet<CubeBlockComponent>()?.Grid;
        if (grid is null) return null;
        var attached = projections.AllProjections(grid).Select(p => p.Source).OfType<ProjectionSourceComponent>().ToList();
        if (attached.Count == 0) return null;
        return Placed(GameConverterLocator.Name(grid), attached, grid);
    }

    /// <summary>The unbuilt blocks of <paramref name="sources"/> plus the unfinished blocks of <paramref name="grid"/>.</summary>
    private static BlueprintCandidate Placed(string? name, IReadOnlyList<ProjectionSourceComponent> sources, CubeGridComponent? grid)
    {
        var unbuilt = new Dictionary<string, int>();
        foreach (var source in sources)
            if (source.ProjectionData is { } bundle)
                CountUnbuilt(bundle, unbuilt);
        var unfinished = grid is null ? [] : Unfinished(grid);
        return BlueprintCandidate.Placed(string.IsNullOrWhiteSpace(name) ? "placed blueprint" : name, unbuilt, unfinished);
    }

    /// <summary>The blueprint name: the projection's root grid DisplayName.</summary>
    private static string? NameOf(ProjectionSourceComponent source)
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): EntityBundle ProjectionSourceComponent.ProjectionData;
        //   field LocalizableText CubeGridObjectBuilder.DisplayName; LocalizableText.EvaluateText().
        // Seen live: it evaluates to the blueprint's name (often just "Grid").
        var bundle = source.ProjectionData;
        if (bundle is null) return null;
        foreach (var root in bundle.RootBuilders)
            foreach (var ob in root.ObjectBuilders)
                if (ob is CubeGridObjectBuilder grid && grid.DisplayName.EvaluateText() is { } name && !string.IsNullOrWhiteSpace(name))
                    return name;
        return null;
    }

    /// <summary>Adds block id (CubeBlockDefinition Guid) to count for every block still in the projection.</summary>
    private static void CountUnbuilt(EntityBundle bundle, Dictionary<string, int> counts)
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): Span<EntityObjectBuilder> EntityBundle.RootBuilders;
        //   HierarchyComponentObjectBuilder.Children; static TDefinition
        //   EntityObjectBuilderFunctions.TryGetDefinition<TComponent, TDefinition>(EntityCompositeDefinition).
        // Read from the game assemblies: ProjectionSourceComponent.ChildRef.TryGet only resolves blocks
        //   under the first Roots builders, so the other builders of the bundle are not projected.
        // Seen live: each child of a projection's root grid builder resolves to its CubeBlockDefinition
        //   (armor, conveyor, thruster, cockpit), and a fully welded projection has no children left.
        void Visit(EntityObjectBuilder eob, int depth)
        {
            if (depth > 16) return; // guard against a malformed hierarchy
            if (depth > 0 && eob.Definition is { } composite
                && EntityObjectBuilderFunctions.TryGetDefinition<CubeBlockComponent, CubeBlockDefinition>(composite) is { } block)
            {
                var id = block.Guid.ToString();
                counts[id] = counts.GetValueOrDefault(id) + 1;
            }
            foreach (var ob in eob.ObjectBuilders)
                if (ob is HierarchyComponentObjectBuilder hierarchy)
                    foreach (var child in hierarchy.Children)
                        if (child is not null) Visit(child, depth + 1);
        }
        foreach (var root in bundle.RootBuilders)
            Visit(root, 0);
    }

    /// <summary>Every block of the grid below full build progress, with what finishes it and what is prepaid.</summary>
    private static List<UnfinishedBlock> Unfinished(CubeGridComponent grid)
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): CubeGridComponent.VisitAllBlocksWithComponent<T>(Action<T>, bool);
        //   float CubeBlockComponent.EffectiveBuildProgress (BuildProgress times EffectiveIntegrity);
        //   CubeBlockComponent.Definition (CubeBlockDefinition); void CubeBlockDefinition.GetItemsForProgress(
        //   BufferReference<ItemAmount> itemsOut, float progressBegin, float progressEnd, bool includeZeroItems = false,
        //   bool ephemeralFirstItem); FixedPoint CubeBlockComponent.CountPrepaidItem(ItemDefinition);
        //   static Buffer<T, Inline16<T>> Buffer.Inline16<T>(string debugName); BufferReference<T> Buffer<T, TStorage>.GetReference().
        // Read from the game assemblies: the welder's SecureItemForWeld computes what a block still needs
        //   the same way, GetItemsForProgress(buffer, currentBuildProgress, 1f) minus CountPrepaidItem.
        // Seen live: EffectiveBuildProgress below 1 on unfinished blocks of a real grid.
        // UNVERIFIED (live): GetItemsForProgress and CountPrepaidItem results (a buffer cannot be passed
        //   through the dev bridge), and includeSubgrids false missing blocks on rotor or piston subgrids.
        var result = new List<UnfinishedBlock>();
        grid.VisitAllBlocksWithComponent<CubeBlockComponent>(block =>
        {
            var progress = block.EffectiveBuildProgress;
            if (!(progress < 1f)) return;
            var toFinish = new Dictionary<string, int>();
            var prepaid = new Dictionary<string, int>();
            var buffer = Keen.VRage.Library.Memory.Buffer.Inline16<ItemAmount>("Se2AutoFabrication.Unfinished");
            try
            {
                var items = buffer.GetReference();
                block.Definition.GetItemsForProgress(items, progress, 1f);
                for (var i = 0; i < items.Count; i++)
                {
                    var entry = items[i];
                    if (entry.Item is null) continue;
                    var key = GameBlockCatalog.ItemId(entry.Item);
                    toFinish[key] = toFinish.GetValueOrDefault(key) + GameBlockCatalog.Units(entry.Amount);
                    prepaid[key] = FixedPoint.Floor(block.CountPrepaidItem(entry.Item)).ToIntSafe();
                }
            }
            finally
            {
                buffer.Dispose();
            }
            result.Add(new UnfinishedBlock(toFinish, prepaid));
        }, false);
        return result;
    }
}
