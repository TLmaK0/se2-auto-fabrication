using Se2AutoFabrication.Core;

namespace Se2AutoFabrication.Plugin;

// Game-free seams. Everything behind these interfaces is a game call (see GameAdapter.cs) or a file
// reader; everything in front of them is Core logic, so it can be tested without the game.
//
// Ids: a block id is the block's EntityCompositeDefinition Guid (what a blueprint stores; a
// CubeBlockDefinition Guid is also accepted) and an item id is the ItemDefinition Guid, both
// formatted with Guid.ToString() ("D" format). Every implementation must use the same ids.

/// <summary>The blueprint to fabricate. In game: <c>LoadedBlueprint</c>, read by <c>GameBlueprints</c>.</summary>
public interface IBlueprintSource
{
    /// <summary>Shown to the player: the blueprint's or the projection's name.</summary>
    string Name { get; }

    /// <summary>Block id to how many of that block the blueprint has; null when none is loaded.
    /// For a placed blueprint, only the blocks still unbuilt (projected).</summary>
    IReadOnlyDictionary<string, int>? CountBlocks();

    /// <summary>
    /// A placed blueprint's blocks that exist but are not finished; null for a saved blueprint, which
    /// is fabricated whole. When not null, only what the placed blueprint still lacks is fabricated.
    /// </summary>
    IReadOnlyList<UnfinishedBlock>? Unfinished() => null;
}

/// <summary>Block costs, from the game's definitions.</summary>
public interface IBlockCatalog
{
    /// <summary>Block id to its components (item id to amount), for the given block ids.</summary>
    /// <exception cref="KeyNotFoundException">A block id is unknown to the game.</exception>
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> GetBlockCosts(IEnumerable<string> blockIds);
}

/// <summary>Item facts the converter choice needs, from the game's item definitions.</summary>
public interface IItemCatalog
{
    /// <summary>True when the item is a raw material (in game: an ore). Unknown items are not.</summary>
    bool IsRawMaterial(string itemId);

    /// <summary>The name the player sees for the item; the id itself when it is unknown.</summary>
    string DisplayName(string itemId);
}

/// <summary>One production block (assembler, smelter, refinery...) that can receive a queue.</summary>
public interface IConverterTarget
{
    string Name { get; }

    /// <summary>Recipes this converter can run, keyed by a stable recipe id.</summary>
    IReadOnlyDictionary<string, Recipe> GetRecipes();

    /// <summary>
    /// How many more recipes the queue takes (in game: MaxQueueSize minus the entries already queued).
    /// A recipe equal to the last queued one may still join it when this is 0.
    /// </summary>
    int FreeQueueSlots { get; }

    /// <summary>Queues a recipe; false when the converter refused (in game 4.1.1.97 only a full queue).</summary>
    bool TryEnqueue(string recipeId, int runs);

    /// <summary>
    /// Item id to amount this converter's queue will still make for the player: recipe outputs times
    /// remaining runs, the recipe being crafted included. Entries another converter requested as
    /// ingredients for its own recipe are left out, since that converter consumes them.
    /// </summary>
    IReadOnlyDictionary<string, int> Queued();
}

/// <summary>
/// The converters that may receive the queue, and, when there is none, why (shown to the player).
/// <c>WhyNone</c> completes "Nothing queued for 'X': ...". <c>InStock</c> is item id to amount stored on
/// the same grids; null counts as nothing stored. <c>Preferred</c> is the index of the production block
/// the player aims at, preferred over others of its kind; null when none.
/// </summary>
public sealed record ConverterSearch(
    IReadOnlyList<IConverterTarget> Converters,
    string? WhyNone = null,
    IReadOnlyDictionary<string, int>? InStock = null,
    int? Preferred = null);

/// <summary>Lists the converters that may receive the queue.</summary>
public interface IConverterLocator
{
    ConverterSearch FindAll();
}

/// <summary>Player-visible feedback.</summary>
public interface INotifier
{
    void Info(string message);
}
