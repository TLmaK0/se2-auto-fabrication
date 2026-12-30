using Keen.Game2.Client.GameSystems.Blueprints;
using Keen.Game2.Simulation.RuntimeSystems.CoreScenes;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.ObjectBuilders;
using Keen.VRage.Library.Utils;

namespace Se2AutoFabrication.Plugin;

// Reads a saved blueprint through the game's own blueprint system (client side). Markers as in
// GameAdapter.cs. The block walk mirrors a headless probe that read a real blueprint with the
// game's serializer (81 blocks, matching its metadata); the in-game path has not been run.

/// <summary>A blueprint already read into block counts. Game-free.</summary>
public sealed class LoadedBlueprint(string name, IReadOnlyDictionary<string, int> counts) : IBlueprintSource
{
    public string Name => name;

    public IReadOnlyDictionary<string, int>? CountBlocks() => counts;
}

internal static class GameBlueprints
{
    /// <summary>The game's blueprint service, or null when it cannot be found.</summary>
    public static IBlueprints? Find(Session clientSession)
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): static T GameEntityExtensions.TryGet<T>(this Session)
        //   (no constraint on T); BlueprintSystemComponent : Component, IBlueprints, ISingleKeyService<IBlueprints>.
        // UNVERIFIED: the session resolves IBlueprints as a keyed service. Fallback: scan the core
        //   scene's entities for the component (where it is mounted was not read).
        var service = clientSession.TryGet<IBlueprints>();
        if (service is not null) return service;

        // VERIFIED-SIGNATURE (game 4.1.1.97): GameCoreScene.Entities (List<Entity>), Entity.Components
        //   (ImmutableArray<Component>).
        if (Singleton<VRageCore>.Instance.Engine?.Scene?.UserObject is not GameCoreScene core) return null;
        foreach (var entity in core.Entities)
            foreach (var component in entity.Components)
                if (component is IBlueprints found)
                    return found;
        return null;
    }

    /// <summary>The most recently edited local blueprint, not yet loaded. Null when there is none.</summary>
    public static async Task<Blueprint?> FindLatestAsync(IBlueprints blueprints)
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): IAsyncEnumerable<Blueprint> IBlueprints.EnumerateAllAsync(
        //   UGCEnumerationFlags flags, bool forceRefresh); UGCEnumerationFlags.IncludeLocal;
        //   Blueprint.Meta (BlueprintMetadata); BlueprintMetadata.LastEdited (DateTime).
        // The fallback when nothing is selected in the blueprint screen (see BlueprintScreenReader).
        Blueprint? latest = null;
        await foreach (var blueprint in blueprints.EnumerateAllAsync(UGCEnumerationFlags.IncludeLocal, false))
            if (blueprint is not null && (latest is null || blueprint.Meta.LastEdited > latest.Meta.LastEdited))
                latest = blueprint;
        return latest;
    }

    /// <summary>The name the player sees for a blueprint: its title, or its id when it has none.</summary>
    public static string NameOf(Blueprint blueprint)
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): BlueprintMetadata.BaseMetadata (UGCBaseMetadata?), UGCBaseMetadata.Title.
        var name = blueprint.Meta.BaseMetadata?.Title;
        return string.IsNullOrWhiteSpace(name) ? blueprint.Id.ToString() : name;
    }

    /// <summary>Reads a blueprint's grid into block counts, shown to the player as <paramref name="label"/>. Null when it fails to load.</summary>
    public static async Task<LoadedBlueprint?> LoadAsync(Blueprint blueprint, IBlueprints blueprints, string label)
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): Keen Task<BlueprintEntityBundle> Blueprint.TryLoadGridAsync(object lifetime);
        //   BlueprintEntityBundle.Bundle (EntityBundle).
        // The lifetime is the blueprint system itself, as in the game: BlueprintSystemComponent builds
        //   every Blueprint with itself as the blueprint-system lifetime, and BlueprintActionHandler runs
        //   its blueprint tasks under Task.SetLifetime(_blueprintSystem). It is a DCS Component, so the
        //   game resolves EntityLifetimeAdapter for it (the load is cancelled when its entity leaves the
        //   scene). A Session has no lifetime adapter and throws "No lifetime adapter found".
        // VERIFIED-SIGNATURE (game 4.1.1.97): class BlueprintSystemComponent : Component, IBlueprints;
        //   Component is [WithLifetimeAdapter(typeof(EntityLifetimeAdapter))].
        // A selected blueprint comes from the terminal's own IBlueprints (owningSession.Get<IBlueprints>()),
        //   the same service Find returns, so the same lifetime applies.
        var loaded = await blueprint.TryLoadGridAsync(blueprints);
        if (loaded?.Bundle is null) return null;
        return new LoadedBlueprint(label, CountBlocks(loaded.Bundle));
    }

    /// <summary>Block id (the block's EntityCompositeDefinition Guid) to count, over every root grid of the bundle.</summary>
    internal static Dictionary<string, int> CountBlocks(EntityBundle bundle)
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): EntityBundle.Builders (List<EntityObjectBuilder>), EntityBundle.Roots (int);
        //   EntityObjectBuilder.ObjectBuilders (KeyedList<Guid, object>), .Definition (EntityCompositeDefinition);
        //   HierarchyComponentObjectBuilder.Children (KeyedList<Guid, EntityObjectBuilder>); CubeBlockObjectBuilder.
        var counts = new Dictionary<string, int>();
        void Visit(EntityObjectBuilder eob, int depth)
        {
            if (depth > 16) return; // guard against a malformed hierarchy
            HierarchyComponentObjectBuilder? hierarchy = null;
            var isBlock = false;
            foreach (var ob in eob.ObjectBuilders)
            {
                if (ob is HierarchyComponentObjectBuilder h) hierarchy = h;
                else if (ob is CubeBlockObjectBuilder) isBlock = true;
            }
            if (isBlock && eob.Definition is not null)
            {
                var id = eob.Definition.Guid.ToString();
                counts[id] = counts.GetValueOrDefault(id) + 1;
            }
            if (hierarchy is null) return;
            foreach (var child in hierarchy.Children)
                if (child is not null) Visit(child, depth + 1);
        }
        for (var i = 0; i < bundle.Roots && i < bundle.Builders.Count; i++)
            Visit(bundle.Builders[i], 0);
        return counts;
    }
}
