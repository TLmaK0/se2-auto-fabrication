using Keen.Game2.Game.SessionComponents;
using Keen.Game2.Simulation.RuntimeSystems.CoreScenes;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Definitions;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Diagnostics;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Se2AutoFabrication.Core;

namespace Se2AutoFabrication.Plugin;

// The ONLY file, with Hotkey.cs, GameBlueprints.cs and Plugin.cs, that talks to the game. It compiles against
// game 4.1.1.97 but has NOT been run in game yet.
//   VERIFIED-SIGNATURE (game 4.1.1.97): the member exists with this signature, read from the game
//     assemblies' metadata. Says nothing about runtime behaviour.
//   UNVERIFIED: a behaviour or threading assumption nobody has checked in game.
// Sources (MIT): KeenSoftwareHouse/Se2PrototypeHubandSkill (api-cookbook.md, core/Sessions.cs) and
// viligante8/SpaceEngineers2BuildPlanner (notes/build-planner-api.md).

/// <summary>Finds the client and server world sessions. Logic adapted from Keen's core/Sessions.cs (MIT).</summary>
internal static class GameSessions
{
    /// <summary>The client session (UI, input, client blueprint system). Null in a menu.</summary>
    public static Session? FindClient()
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): as in FindServer.
        // UNVERIFIED: Scene.UserObject is the GameCoreScene (Keen's Sessions.cs).
        var engine = Singleton<VRageCore>.Instance.Engine;
        if (engine?.Scene?.UserObject is not GameCoreScene core) return null;
        return core.GameClient?.TryGet<WorldSessionComponent>()?.OwnedSession;
    }

    /// <summary>The authoritative (server) session: in single player, the in-process one. Null in a menu or as a client of someone else's game.</summary>
    public static Session? FindServer()
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): Singleton<T>.Instance, VRageCore.Engine (Entity),
        //   Entity.Scene, GameCoreScene.GameClient/GameServer/Entities, WorldSessionComponent.OwnedSession.
        // UNVERIFIED: Scene.UserObject is the GameCoreScene, and in single player GameServer is null so
        //   the server is the other WorldSessionComponent (Keen's Sessions.cs, seen in game by Keen).
        var engine = Singleton<VRageCore>.Instance.Engine;
        if (engine?.Scene?.UserObject is not GameCoreScene core) return null;

        var clientEntity = core.GameClient;
        var client = clientEntity?.TryGet<WorldSessionComponent>()?.OwnedSession;
        var server = core.GameServer?.TryGet<WorldSessionComponent>()?.OwnedSession;
        if (server is not null) return server;

        foreach (var e in core.Entities)
        {
            if (ReferenceEquals(e, clientEntity)) continue;
            var s = e.TryGet<WorldSessionComponent>()?.OwnedSession;
            if (s is not null && !ReferenceEquals(s, client)) return s;
        }
        return null;
    }
}

/// <summary>Block costs from the game's CubeBlockDefinitions.</summary>
internal sealed class GameBlockCatalog : IBlockCatalog
{
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> GetBlockCosts(IEnumerable<string> blockIds)
    {
        var costs = new Dictionary<string, IReadOnlyDictionary<string, int>>();
        foreach (var id in blockIds)
        {
            var block = FindBlock(id) ?? throw new KeyNotFoundException($"Unknown block definition '{id}'.");

            // VERIFIED-SIGNATURE (game 4.1.1.97): CubeBlockDefinition.Items is ImmutableArray<ItemAmount>;
            //   ItemAmount has fields Item (ItemDefinition) and Amount (FixedPoint).
            // Items is the full build cost of one block: it is filled by ComputeRecipeAmounts (recipe
            //   CriticalItems then OptionalItems, each multiplied by a mass-based scale), read from the
            //   game assemblies and recomputed offline from the game data. It may list an item twice
            //   (critical plus optional part), so amounts are summed.
            // UNVERIFIED: values read live from a running game (only the offline recomputation was checked).
            var cost = new Dictionary<string, int>();
            foreach (var entry in block.Items)
            {
                var key = ItemId(entry.Item);
                cost[key] = cost.GetValueOrDefault(key) + Units(entry.Amount);
            }
            costs[id] = cost;
        }
        return costs;
    }

    /// <summary>The CubeBlockDefinition for a block id: a block's EntityCompositeDefinition Guid (what a blueprint stores), or a CubeBlockDefinition Guid.</summary>
    private static CubeBlockDefinition? FindBlock(string id)
    {
        if (!Guid.TryParse(id, out var guid)) return null;
        // VERIFIED-SIGNATURE (game 4.1.1.97): DefinitionManager : Singleton<DefinitionManager>,
        //   bool TryGetDefinition<T : Definition>(Guid, out T); EntityCompositeDefinition.Definitions
        //   (ImmutableArray<Definition>).
        // UNVERIFIED: a block's composite lists its CubeBlockDefinition among Definitions (Keen's
        //   api-cookbook.md: "eob.Definition.Definitions.OfType<CubeBlockDefinition>()").
        var definitions = Singleton<DefinitionManager>.Instance;
        if (definitions.TryGetDefinition<EntityCompositeDefinition>(guid, out var composite) && composite is not null)
            return composite.Definitions.OfType<CubeBlockDefinition>().FirstOrDefault();
        return definitions.TryGetDefinition<CubeBlockDefinition>(guid, out var block) ? block : null;
    }

    // VERIFIED-SIGNATURE (game 4.1.1.97): Definition.Guid (Guid).
    internal static string ItemId(ItemDefinition item) => item.Guid.ToString();

    // VERIFIED-SIGNATURE (game 4.1.1.97): static FixedPoint.Ceiling(FixedPoint), int FixedPoint.ToIntSafe().
    // Components are whole units; rounding up never under-produces.
    internal static int Units(FixedPoint amount) => FixedPoint.Ceiling(amount).ToIntSafe();
}

/// <summary>Item facts from the game's ItemDefinitions.</summary>
internal sealed class GameItemCatalog : IItemCatalog
{
    // VERIFIED-SIGNATURE (game 4.1.1.97): ItemDefinition.Type (ItemTypes), enum ItemTypes { Ore, Material,
    //   Component, Item, Consumable, ... }.
    // Seen in game 4.1.1.97 through the dev bridge: every Smelter250 and Refinery750 recipe consumes only
    //   Ore items, every Assembler500 and Fabricator1000 recipe only Component items. All four use the
    //   same ItemConverterComponent, ItemConverterDefinition and recipe category, so recipe inputs are
    //   the only public, data-driven way to tell an assembler from a smelter.
    public bool IsRawMaterial(string itemId) => Find(itemId)?.Type == ItemTypes.Ore;

    // VERIFIED-SIGNATURE (game 4.1.1.97): ItemDefinition.DisplayName (LocKey), string LocKey.EvaluateText(
    //   Func<string, string> filter = null). Seen in game: "Steel Plate" for ItemSteelPlate.
    public string DisplayName(string itemId)
    {
        var name = Find(itemId)?.DisplayName.EvaluateText();
        return string.IsNullOrWhiteSpace(name) ? itemId : name;
    }

    private static ItemDefinition? Find(string itemId) =>
        Guid.TryParse(itemId, out var guid)
        && Singleton<DefinitionManager>.Instance.TryGetDefinition<ItemDefinition>(guid, out var item)
            ? item
            : null;
}

/// <summary>One converter block (assembler, smelter, refinery...) on the server session.</summary>
internal sealed class GameConverter(ItemConverterComponent converter) : IConverterTarget
{
    private Dictionary<string, ItemRecipeDefinition>? _definitions;

    // VERIFIED-SIGNATURE (game 4.1.1.97): Component.Entity (Entity), Entity.DebugName (string).
    public string Name => converter.Entity?.DebugName ?? "converter";

    /// <summary>Recipe id (recipe definition Guid) to the game's recipe.</summary>
    internal IReadOnlyDictionary<string, ItemRecipeDefinition> Definitions => _definitions ??= ReadDefinitions();

    public IReadOnlyDictionary<string, Recipe> GetRecipes() =>
        Definitions.ToDictionary(kv => kv.Key, kv => ToCore(kv.Value));

    public bool TryEnqueue(string recipeId, int runs)
    {
        try
        {
            // VERIFIED-SIGNATURE (game 4.1.1.97): public bool ItemConverterComponent.TryEnqueueRecipe(
            //   ItemRecipeDefinition recipe, int repeatTimes).
            // UNVERIFIED: safe to call from the engine update queue on the server session, and false
            //   means refused (for example a full queue). Keen's api-cookbook.md: "(engine thread)".
            return converter.TryEnqueueRecipe(Definitions[recipeId], runs);
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] enqueue failed: {e}");
            return false;
        }
    }

    private Dictionary<string, ItemRecipeDefinition> ReadDefinitions()
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): ItemConverterComponent.Definition (field,
        //   ItemConverterDefinition); ItemConverterDefinition.RecipeDefinitions is
        //   ListDictionaryReader<ItemConverterRecipeCategoryDefinition, ItemRecipesDefinition>, an
        //   IReadOnlyDictionary<TKey, ListReader<TValue>>; ItemRecipesDefinition.Recipes is
        //   ImmutableArray<ItemRecipeDefinition>.
        // UNVERIFIED: a recipe listed under two categories is the same definition (deduplicated by Guid).
        var result = new Dictionary<string, ItemRecipeDefinition>();
        foreach (var category in converter.Definition.RecipeDefinitions)
            foreach (var recipes in category.Value)
                foreach (var recipe in recipes.Recipes)
                    result.TryAdd(recipe.Guid.ToString(), recipe);
        return result;
    }

    // VERIFIED-SIGNATURE (game 4.1.1.97): ItemRecipeDefinition.Inputs / Outputs are
    //   ImmutableArray<ItemAmount>; TimeToConvert is TimeSpan.
    // UNVERIFIED: TimeToConvert is the duration of one run before SpeedMultiplier is applied.
    private static Recipe ToCore(ItemRecipeDefinition recipe) =>
        new(Sum(recipe.Inputs), Sum(recipe.Outputs), recipe.TimeToConvert.TotalSeconds);

    private static Dictionary<string, int> Sum(IEnumerable<ItemAmount> amounts)
    {
        var result = new Dictionary<string, int>();
        foreach (var a in amounts)
        {
            var key = GameBlockCatalog.ItemId(a.Item);
            result[key] = result.GetValueOrDefault(key) + GameBlockCatalog.Units(a.Amount);
        }
        return result;
    }
}

/// <summary>
/// Every converter on every grid of the server session. Which one gets which item is Core's
/// <see cref="ConverterChoice"/>. MVP: the aimed-at or selected block, and the player's own grid, are
/// not used yet.
/// </summary>
internal sealed class GameConverterLocator(Session server) : IConverterLocator
{
    public IReadOnlyList<IConverterTarget> FindAll()
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): Session.Scene, Scene.IsCurrentThreadDCS().
        // UNVERIFIED: GetEntitiesOfType asserts off a DCS-synchronised thread (Keen's api-cookbook.md),
        //   and the engine update queue is such a thread outside world loading.
        if (!server.Scene.IsCurrentThreadDCS())
        {
            Log.Default.WriteLine(LogSeverity.Warning, $"[{Plugin.Name}] not on a DCS thread; skipped.");
            return [];
        }

        var found = new List<IConverterTarget>();
        // VERIFIED-SIGNATURE (game 4.1.1.97): IEnumerable<Entity> Session.GetEntitiesOfType<T : Component>();
        //   CubeGridComponent.VisitAllBlocksWithComponent<T : Component>(Action<T> visitor, bool includeSubgrids).
        // UNVERIFIED: GetEntitiesOfType<CubeGridComponent> lists every grid, subgrids included, so
        //   includeSubgrids is false to visit each block once.
        foreach (var gridEntity in server.GetEntitiesOfType<CubeGridComponent>())
        {
            var grid = gridEntity?.TryGet<CubeGridComponent>();
            if (grid is null) continue;
            grid.VisitAllBlocksWithComponent<ItemConverterComponent>(c => found.Add(new GameConverter(c)), false);
        }
        return found;
    }
}

/// <summary>Logs and shows a message to the player.</summary>
internal sealed class GameNotifier(Action<string> show) : INotifier
{
    public void Info(string message)
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): Log.Default (static Log), Log.WriteLine(string).
        Log.Default.WriteLine($"[{Plugin.Name}] {message}");
        show(message);
    }
}
