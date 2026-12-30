using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Simulation.GameSystems.BlockPlacement.Projections;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.Tools;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.ObjectBuilders;
using Keen.VRage.Library.Mathematics;
using Se2AutoFabrication.Core;

namespace Se2AutoFabrication.Plugin;

// Reads the placed, unfinished blueprint whose ghost blocks the local player aims at, on the server
// session. Read-only: public properties and lookups that change nothing. Markers as in GameAdapter.cs.
//
// A placed blueprint is a projection entity (RootedProjection_ServerComposition) carrying a
// ProjectionSourceComponent. Its ProjectionData bundle holds the blocks not yet built: welding a
// block materializes it into the real grid the projection is attached to (and removes it from the
// projection). Only aiming at the ghost blocks themselves picks a projection: aiming at a real grid
// never does, even when projections are attached to it.
internal static class AimedProjectionReader
{
    /// <summary>How far along the look ray ghost blocks are looked for, in metres.</summary>
    private const double MaxReach = 30;

    /// <summary>Step along the look ray between two ghost-cell lookups, in metres (below one small cell).</summary>
    private const double RayStep = 0.1;

    /// <summary>
    /// The projection whose ghost blocks the local player aims at, or null when they aim at none.
    /// Engine thread.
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
        foreach (var character in server.GetEntitiesOfType<CharacterComponent>())
        {
            if (character is null || !GameConverterLocator.IsOwnedBy(character, me.Value)) continue;
            if (character.TryGet<CharacterLifeComponent>() is { IsAlive: false }) continue;
            var aimed = Aimed(character, projections, me.Value);
            return aimed is { } found ? Placed(found, projections) : null;
        }
        return null;
    }

    /// <summary>The projection the character aims at, and the point on it, or null.</summary>
    private static (ProjectionSourceComponent Source, Vector3D Point)? Aimed(
        Entity character, GridProjectionsSessionComponent projections, IdentityId me)
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): InteractedEntityProviderServerComponent.InteractedEntity (Entity)
        //   and InteractionPoint (Vector3D?).
        // Read from the game assemblies: the welder (IntegrityToolComponent) takes InteractedEntity and
        //   tries TryGet<ProjectionSourceComponent>() on it, so with a welder out it can be the projection.
        // Seen live, empty-handed and aiming at ghost blocks: InteractedEntity null on the server and on
        //   the client, and CurrentInteraction.ProjectionTargetBlock names no projection. So the look ray
        //   is cast against the projections below instead.
        var provider = character.TryGet<InteractedEntityProviderServerComponent>();
        var interacted = provider?.InteractedEntity;

        // VERIFIED-SIGNATURE (game 4.1.1.97): Entity.Components (ImmutableArray<Component>);
        //   WorldTransform CharacterApproximateToolOriginProviderComponent.WorldTransform (IToolOriginProvider,
        //   the origin the game's RaycastEntityDetectorComponent casts its look ray from);
        //   WorldTransform.Position (Vector3D), WorldTransform.Orientation (Quaternion), Vector3 Quaternion.GetForward().
        // Seen live: the player's server character has it, and the ray from its position along GetForward()
        //   hit a ghost block of the projection the owner was aiming at, 5.3 m away.
        var origin = character.Components.OfType<CharacterApproximateToolOriginProviderComponent>().FirstOrDefault();
        if (origin is null) return null;
        var transform = origin.WorldTransform;
        var from = transform.Position;
        var forward = new Vector3D(transform.Orientation.GetForward());
        // UNVERIFIED (live): with a welder out, InteractedEntity is the projection (read from the game
        //   assemblies only); its InteractionPoint, else the player's position, is the aimed point.
        if (interacted?.TryGet<ProjectionSourceComponent>() is { } direct)
            return (direct, provider!.InteractionPoint ?? from);

        var ray = new LineD(from, from + forward * MaxReach);

        // VERIFIED-SIGNATURE (game 4.1.1.97): readonly HashSet<GridProjectionAABBComponent>
        //   GridProjectionsSessionComponent.Projections; BoundingBoxD GridProjectionAABBComponent.AggregatedWorldBoundingBox;
        //   bool BoundingBoxD.Intersect(in LineD, out double tmin, out double tmax) (distances along the line,
        //   clipped to it); ChildRef? GridProjectionAABBComponent.TryGetBlockAt(Vector3D) (the projection's
        //   unbuilt block at that world point, over every projected grid).
        // Seen live: every projection has an OwnershipComponent owned by the player who placed it; the
        //   ray met the aimed projection's box at 2.6 to 14.8 m and TryGetBlockAt returned a block at 5.3 m.
        var hits = new List<(GridProjectionAABBComponent Projection, double Distance)>();
        foreach (var projection in projections.Projections)
        {
            if (projection?.Source?.ProjectionData is null || !GameConverterLocator.IsOwnedBy(projection.Entity, me)) continue;
            var box = projection.AggregatedWorldBoundingBox;
            if (!box.Intersect(in ray, out var enter, out var exit)) continue;
            var hit = ProjectionAim.FirstOccupied(enter, exit, RayStep, t => projection.TryGetBlockAt(from + forward * t).HasValue);
            if (hit is { } distance) hits.Add((projection, distance));
        }

        // A real block in front of the ghost hides it: the player aims at that block.
        // Seen live: with a tool out, InteractedEntity is the aimed real block.
        // UNVERIFIED (live): InteractionPoint is then that block's hit point (it was null empty-handed).
        double? real = interacted is not null && provider!.InteractionPoint is { } point ? Vector3D.Distance(from, point) : null;
        var aimed = ProjectionAim.Choose(hits.Select(h => (h.Projection, h.Distance)), real);
        if (aimed is null) return null;
        var at = hits.First(h => h.Projection == aimed).Distance;
        return (aimed.Source, from + forward * at);
    }

    /// <summary>The projection's unbuilt blocks, named from the projection itself, with where to fabricate.</summary>
    private static BlueprintCandidate Placed((ProjectionSourceComponent Source, Vector3D Point) aimed, GridProjectionsSessionComponent projections)
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): CubeGridComponent? GridProjectionsSessionComponent.TryGetParentGrid(
        //   ProjectionSourceComponent). Seen live: the grid for attached projections, null for free ones.
        var parent = projections.TryGetParentGrid(aimed.Source);
        var unbuilt = new Dictionary<string, int>();
        if (aimed.Source.ProjectionData is { } bundle)
            CountUnbuilt(bundle, unbuilt);

        // The parent grid's own unfinished (half-welded) blocks are NOT counted: nothing public tells
        //   which of them were materialized from this projection (a block keeps no link to it once
        //   welded out of the projection), and counting the whole grid made aiming at a base "build"
        //   the base. Read from the game assemblies: CubeBlockComponent and BuildingInfoComponent carry
        //   no projection reference; only the ProjectionMaterializedSignal says so, at weld time.
        var label = ProjectionLabel.Describe(NameOf(aimed.Source), parent is null ? null : GameConverterLocator.Name(parent));
        return BlueprintCandidate.Placed(label, unbuilt, [], new ProductionHint(parent, aimed.Point));
    }

    /// <summary>
    /// The projection's own name: its root grid's DisplayName in the projection data. Never the parent
    /// grid's name. ProjectionSourceComponent has no blueprint metadata (no title or blueprint id) to use.
    /// </summary>
    private static string? NameOf(ProjectionSourceComponent source)
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): EntityBundle ProjectionSourceComponent.ProjectionData;
        //   field LocalizableText CubeGridObjectBuilder.DisplayName; LocalizableText.EvaluateText().
        // Seen live over 18 projections: the blueprint grid's own name, independent of the parent grid
        //   (the one attached to a grid named after the owner's base reads "Grid"); often just "Grid".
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
}
