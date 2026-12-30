using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.Game2.Game.SessionComponents;
using Keen.Game2.Simulation.GameSystems.Ownership;
using Keen.Game2.Simulation.GameSystems.Physicss;
using Keen.Game2.Simulation.RuntimeSystems.CoreScenes;
using Keen.Game2.Simulation.Utils;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.Characters;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.Game2.Simulation.WorldObjects.Shared;
using Keen.Game2.Simulation.WorldObjects.Tools;
using Keen.VRage.Core;
using Keen.VRage.Core.Game.Components;
using Keen.VRage.Core.Game.Data;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.DCS.Components;
using Keen.VRage.DCS.Definitions;
using Keen.VRage.Library.Definitions;
using Keen.VRage.Library.Diagnostics;
using Keen.VRage.Library.Mathematics;
using Keen.VRage.Library.Utils;
using Se2AutoFabrication.Core;

namespace Se2AutoFabrication.Plugin;

// The ONLY files that talk to the game are this one, Hotkey.cs, GameBlueprints.cs, GameShipTransfer.cs, the *Reader.cs files and Plugin.cs. It compiles against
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

    /// <summary>
    /// The local player's living character on the server session, and the player's identity. Null when
    /// there is none (respawn screen, menu), or off a DCS-synchronised thread. Engine thread.
    /// </summary>
    public static (Entity Character, IdentityId Me)? LocalCharacter(Session client, Session server)
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): Session.Scene, Scene.IsCurrentThreadDCS(); static T
        //   GameEntityExtensions.TryGet<T>(this Session); IdentityId ClientPlayersSessionComponent.LocalPlayerIdentity;
        //   IEnumerable<Entity> Session.GetEntitiesOfType<T : Component>(); CharacterLifeComponent.IsAlive.
        // UNVERIFIED: GetEntitiesOfType asserts off a DCS-synchronised thread (Keen's api-cookbook.md),
        //   and the engine update queue is such a thread outside world loading.
        // Seen in game 4.1.1.97 through the dev bridge: the server session lists the player's character
        //   under CharacterComponent, owned by the local identity; dead bodies stay listed, so IsAlive is
        //   checked; with the player on the respawn screen no character of theirs is listed.
        if (!server.Scene.IsCurrentThreadDCS()) return null;
        var me = client.TryGet<ClientPlayersSessionComponent>()?.LocalPlayerIdentity;
        if (me is null) return null;
        foreach (var character in server.GetEntitiesOfType<CharacterComponent>())
        {
            if (character is null || !GameConverterLocator.IsOwnedBy(character, me.Value)) continue;
            if (character.TryGet<CharacterLifeComponent>() is { IsAlive: false }) continue;
            return (character, me.Value);
        }
        return null;
    }
}

/// <summary>
/// The real grid the player aims at, directly or through one of its blocks, and the production block
/// aimed at when it is one.
/// </summary>
internal sealed record AimedGrid(CubeGridComponent Grid, ItemConverterComponent? Converter);

/// <summary>Reads the real grid the local player aims at, on the server session. Read-only.</summary>
internal static class AimedGridReader
{
    /// <summary>The aimed real grid, or null when the player aims at none (or at a projection). Engine thread.</summary>
    public static AimedGrid? Read(Session client, Session server)
    {
        if (GameSessions.LocalCharacter(client, server) is not { } local) return null;

        // VERIFIED-SIGNATURE (game 4.1.1.97): InteractedEntityProviderServerComponent.InteractedEntity (Entity);
        //   CubeBlockComponent.Grid (CubeGridComponent); T? Entity.TryGet<T>().
        // Seen in game 4.1.1.97 through the dev bridge: with a tool out, InteractedEntity is the aimed-at
        //   block (a Refinery750) on the server, and CubeBlockComponent.Grid is its grid; aiming at ghost
        //   blocks, it is the projection entity, which is never taken for a real grid.
        // UNVERIFIED (live): empty-handed, InteractedEntity names the aimed real block too.
        var entity = local.Character.TryGet<InteractedEntityProviderServerComponent>()?.InteractedEntity;
        if (entity is null || AimedProjectionReader.IsProjection(entity)) return null;
        var grid = entity.TryGet<CubeGridComponent>() ?? entity.TryGet<CubeBlockComponent>()?.Grid;
        return grid is null ? null : new AimedGrid(grid, entity.TryGet<ItemConverterComponent>());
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
        // Seen in game 4.1.1.97: TryGetDefinition<T> throws InvalidCastException (instead of returning
        //   false) when the Guid names a definition of another type, e.g. a CubeBlockDefinition Guid
        //   asked as EntityCompositeDefinition. So ask for the base Definition and test its type.
        var definitions = Singleton<DefinitionManager>.Instance;
        if (!definitions.TryGetDefinition<Definition>(guid, out var definition) || definition is null) return null;
        return definition switch
        {
            CubeBlockDefinition block => block,
            EntityCompositeDefinition composite => composite.Definitions.OfType<CubeBlockDefinition>().FirstOrDefault(),
            _ => null,
        };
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

    internal static ItemDefinition? Find(string itemId) =>
        Guid.TryParse(itemId, out var guid)
        && Singleton<DefinitionManager>.Instance.TryGetDefinition<Definition>(guid, out var definition)
            ? definition as ItemDefinition // see FindBlock: a typed lookup throws on a type mismatch
            : null;
}

/// <summary>One converter block (assembler, smelter, refinery...) on the server session.</summary>
internal sealed class GameConverter(ItemConverterComponent converter) : IConverterTarget
{
    private Dictionary<string, ItemRecipeDefinition>? _definitions;

    /// <summary>The name the game's production screen shows for this block, e.g. "Assembler 5 m".</summary>
    // VERIFIED-SIGNATURE (game 4.1.1.97): Component.Entity (Entity), Entity.DebugName (string), static
    //   string? GameEntityExtensions.TryGetLocalizedDisplayName(this Entity, Func<string, string?>? filter = null)
    //   (Keen.Game2.Simulation.Utils), which evaluates the entity's IDisplayNameProvider.DisplayName.
    // Read from the game assemblies (4.1.1.97): the production screen lists blocks with
    //   entity.GetLocalizedDisplayName() (ProductionListItemModelImpl) and follows
    //   FunctionalBlockComponent.DisplayNameProperty. FunctionalBlockComponent (an IDisplayNameProvider)
    //   keeps the name saved with the block, or its definition's LocalizableBlockTypeDisplayName when
    //   that is blank, so a block's custom name, when it has one, wins over its type name.
    // Seen in game 4.1.1.97 through the dev bridge: "Smelter 2.5 m", "Assembler 5 m", "Refinery 7.5 m",
    //   "Fabricator 10 m" and "Gearforge 2.5 m" (with a no-break space before "m"), where DebugName
    //   was e.g. "Smelter250_ServerComposition".
    // UNVERIFIED: a block renamed by the player (no renamed block was seen).
    public string Name
    {
        get
        {
            var name = converter.Entity?.TryGetLocalizedDisplayName();
            return string.IsNullOrWhiteSpace(name) ? converter.Entity?.DebugName ?? "converter" : name;
        }
    }

    /// <summary>Recipe id (recipe definition Guid) to the game's recipe.</summary>
    internal IReadOnlyDictionary<string, ItemRecipeDefinition> Definitions => _definitions ??= ReadDefinitions();

    public IReadOnlyDictionary<string, Recipe> GetRecipes() =>
        Definitions.ToDictionary(kv => kv.Key, kv => ToCore(kv.Value));

    public int FreeQueueSlots
    {
        get
        {
            // VERIFIED-SIGNATURE (game 4.1.1.97): ItemConverterDefinition.MaxQueueSize (int);
            //   Component.Data (DEntityContext); bool DEntityContext.TryGet<T>(out T);
            //   ItemConverterComponent.ConversionQueueData.ConversionQueue (Buffer<ConversionQueueItem>).
            // Read from the game assemblies (4.1.1.97): TryEnqueueRecipe returns false only when
            //   ConversionQueue.Count >= Definition.MaxQueueSize and the recipe cannot join the last
            //   entry (same recipe, no requester). The recipe being crafted is not in ConversionQueue.
            // Seen in game 4.1.1.97 through the dev bridge: MaxQueueSize is 10 on a Smelter250 and
            //   20 on an Assembler500.
            var used = converter.Data.TryGet<ItemConverterComponent.ConversionQueueData>(out var queue)
                ? queue.ConversionQueue.Count
                : 0;
            return Math.Max(0, converter.Definition.MaxQueueSize - used);
        }
    }

    public bool TryEnqueue(string recipeId, int runs)
    {
        try
        {
            // VERIFIED-SIGNATURE (game 4.1.1.97): public bool ItemConverterComponent.TryEnqueueRecipe(
            //   ItemRecipeDefinition recipe, int repeatTimes).
            // Read from the game assemblies (4.1.1.97): false only when the queue is full (see FreeQueueSlots).
            // UNVERIFIED: safe to call from the engine update queue on the server session.
            //   Keen's api-cookbook.md: "(engine thread)".
            return converter.TryEnqueueRecipe(Definitions[recipeId], runs);
        }
        catch (Exception e)
        {
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] enqueue failed: {e}");
            return false;
        }
    }

    public IReadOnlyDictionary<string, int> Queued()
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): struct ItemConverterComponent.ConversionQueueItem with public
        //   fields Recipe (ReferenceHandle<ItemRecipeDefinition>), Times (int) and Requester
        //   (ReferenceHandle<Entity>?); T? ReferenceHandle<T>.GetValueOrDefault() (null when IsEmpty); bool DEntityContext.TryGet<T>(out T).
        // Read from the game assemblies (4.1.1.97): the recipe being crafted is a ConversionQueueItem on the
        //   converter's own data (Data.TryGet<ConversionQueueItem>), not in ConversionQueue; ConvertItems
        //   decrements its Times after each finished run and removes it at 0, so Times is the runs left,
        //   the one in progress included. TryEnqueueRecipe(recipe, n) stores Requester null; the
        //   converter's own child requests (UpdateChildRequests) store the requesting converter.
        // Seen in game 4.1.1.97 through the dev bridge: on a Smelter250, Data.TryGet<ConversionQueueItem>
        //   returned the steel plate recipe being crafted (Times 25) while ConversionQueue held 8 more
        //   entries; player-queued entries had Requester null, and one ingredient request had it set.
        // UNVERIFIED: this method run in game (the members were read one by one through the bridge).
        var entries = new List<(IReadOnlyDictionary<string, int>, int)>();
        void Add(ItemConverterComponent.ConversionQueueItem entry)
        {
            if (entry.Requester.HasValue) return;
            if (entry.Recipe.GetValueOrDefault() is { } recipe) entries.Add((Sum(recipe.Outputs), entry.Times));
        }
        if (converter.Data.TryGet<ItemConverterComponent.ConversionQueueItem>(out var current)) Add(current);
        if (converter.Data.TryGet<ItemConverterComponent.ConversionQueueData>(out var queue))
            foreach (var entry in queue.ConversionQueue)
                Add(entry);
        return StockCheck.Produced(entries);
    }

    /// <summary>The game's converter component.</summary>
    internal ItemConverterComponent Component => converter;

    /// <summary>The inventory the converter pulls its ingredients into; what is there is about to be consumed.</summary>
    // VERIFIED-SIGNATURE (game 4.1.1.97): ItemConverterComponent.InputInventory (field, InventoryComponent).
    internal InventoryComponent InputInventory => converter.InputInventory;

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
/// The converters on the grid the player aims at plus every grid connected to it, only when the
/// player owns the aimed grid, keeping only the connected grids the player owns too (Core's
/// <see cref="PlayerGrids.ForAimed"/>). Grids are never guessed by proximity, nor from where the player
/// stands or sits. The aimed production block, if any, is preferred.
/// Which converter gets which item is Core's <see cref="ConverterChoice"/>.
/// </summary>
internal sealed class GameConverterLocator(Session client, Session server, AimedGrid aimed) : IConverterLocator
{
    public ConverterSearch FindAll()
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): Session.Scene, Scene.IsCurrentThreadDCS().
        // UNVERIFIED: GetEntitiesOfType asserts off a DCS-synchronised thread (Keen's api-cookbook.md),
        //   and the engine update queue is such a thread outside world loading.
        if (!server.Scene.IsCurrentThreadDCS())
        {
            Log.Default.WriteLine(LogSeverity.Warning, $"[{Plugin.Name}] not on a DCS thread; skipped.");
            return new([], "not on the game thread.");
        }

        // VERIFIED-SIGNATURE (game 4.1.1.97): static T GameEntityExtensions.TryGet<T>(this Session);
        //   IdentityId ClientPlayersSessionComponent.LocalPlayerIdentity.
        // Seen in game 4.1.1.97 through the dev bridge: the client session has it, and its identity is
        //   the Owner of the player's server-side character and of the player's grids.
        var players = client.TryGet<ClientPlayersSessionComponent>();
        if (players is null) return new([], "local player not found.");
        var me = players.LocalPlayerIdentity;

        var choice = PlayerGrids.ForAimed(aimed.Grid, Connected, grid => IsOwnedBy(grid.Entity, me));
        if (choice.Status != PlayerGridStatus.Found)
            return new([], $"'{Name(aimed.Grid)}' is not yours.");

        var found = new List<IConverterTarget>();
        // VERIFIED-SIGNATURE (game 4.1.1.97): CubeGridComponent.VisitAllBlocksWithComponent<T : Component>(
        //   Action<T> visitor, bool includeSubgrids).
        // includeSubgrids is false because Connected already lists every linked grid, so each block is
        //   visited once.
        foreach (var grid in choice.Grids)
            grid.VisitAllBlocksWithComponent<ItemConverterComponent>(c => found.Add(new GameConverter(c)), false);
        if (found.Count == 0)
            return new([], $"no production block on {string.Join(", ", choice.Grids.Select(g => $"'{Name(g)}'"))}.");
        var preferred = found.FindIndex(c => ReferenceEquals(((GameConverter)c).Component, aimed.Converter));
        var ingredients = found.OfType<GameConverter>().Select(c => c.InputInventory).ToHashSet();
        return new(found, null, InStock(choice.Grids, ingredients), preferred < 0 ? null : preferred);
    }

    /// <summary>
    /// Item id to amount in every block inventory on the grids (cargo containers, connectors,
    /// production outputs...), except the converters' ingredient inventories, whose items are about to
    /// be consumed by their queues.
    /// </summary>
    private static Dictionary<string, int> InStock(IEnumerable<CubeGridComponent> grids, HashSet<InventoryComponent> skip)
    {
        // VERIFIED-SIGNATURE (game 4.1.1.97): Entity.Components (field, ImmutableArray<Component>);
        //   InventoryComponent.Items (ReadOnlySpan<ItemStack>); ItemStack fields Definition (ItemDefinition)
        //   and Amount (FixedPoint); static FixedPoint.Floor(FixedPoint).
        // Read from the game assemblies (4.1.1.97): a block has one InventoryComponent per inventory (a
        //   converter has an input and an output one), and Entity.TryGet<T> returns only the first, so
        //   every component of the block is checked. Items lists only that inventory's stacks.
        // Seen in game 4.1.1.97 through the dev bridge: a Smelter250 block entity lists two
        //   InventoryComponents in Components, the converter's InputInventory (ore) and OutputInventory
        //   (made items such as steel plate and motors); a CargoContainer750 and a Connector150 have
        //   theirs on the block entity too.
        // UNVERIFIED: Items read live (reflection cannot call a span getter; the same stacks were read
        //   through GetItemDefinition and CountItemAtIndex), and this method run in game.
        var stock = new Dictionary<string, int>();
        foreach (var grid in grids)
            grid.VisitAllBlocksWithComponent<CubeBlockComponent>(block =>
            {
                foreach (var inventory in block.Entity.Components.OfType<InventoryComponent>())
                {
                    if (skip.Contains(inventory)) continue;
                    foreach (var stack in inventory.Items)
                    {
                        if (stack.Definition is null) continue;
                        var key = GameBlockCatalog.ItemId(stack.Definition);
                        stock[key] = stock.GetValueOrDefault(key) + FixedPoint.Floor(stack.Amount).ToIntSafe();
                    }
                }
            }, false);
        return stock;
    }

    // VERIFIED-SIGNATURE (game 4.1.1.97): IEnumerable<Entity> CubeGridComponent.GetAllGridsInShip().
    // Seen in game 4.1.1.97 through the dev bridge: for a base with three ships docked by connectors
    //   (no rotor, hinge or piston on them) it lists all four grids, the grid itself included; for a
    //   lone grid it lists only that grid.
    // UNVERIFIED: grids joined by a rotor, hinge or piston are listed too.
    internal static IEnumerable<CubeGridComponent> Connected(CubeGridComponent grid) =>
        grid.GetAllGridsInShip().Select(e => e?.TryGet<CubeGridComponent>()).OfType<CubeGridComponent>();

    // Seen in game 4.1.1.97 through the dev bridge: ownership is on the grid entity (an
    //   OwnershipComponent); production blocks have none. Grids of other parties are owned by other
    //   identities (NPC grids by small ids such as 1 or 2).
    // UNVERIFIED: faction sharing; a grid owned by a faction mate is left out.
    internal static bool IsOwnedBy(Entity? entity, IdentityId me) =>
        entity?.TryGet<OwnershipComponent>() is { } ownership && ownership.Owner.Equals(me);

    // VERIFIED-SIGNATURE (game 4.1.1.97): CubeGridComponent.DisplayName (LocalizableText),
    //   string LocalizableText.EvaluateText(Func<string, string> filter = null).
    internal static string Name(CubeGridComponent grid)
    {
        var name = grid.DisplayName.EvaluateText();
        return string.IsNullOrWhiteSpace(name) ? "your grid" : name;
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
