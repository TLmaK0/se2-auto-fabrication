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
    /// <summary>Shown to the player, for example the blueprint's file or display name.</summary>
    string Name { get; }

    /// <summary>Block id to how many of that block the blueprint has; null when none is loaded.</summary>
    IReadOnlyDictionary<string, int>? CountBlocks();
}

/// <summary>Block costs, from the game's definitions.</summary>
public interface IBlockCatalog
{
    /// <summary>Block id to its components (item id to amount), for the given block ids.</summary>
    /// <exception cref="KeyNotFoundException">A block id is unknown to the game.</exception>
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> GetBlockCosts(IEnumerable<string> blockIds);
}

/// <summary>The assembler that will receive the queue.</summary>
public interface IAssemblerTarget
{
    string Name { get; }

    /// <summary>Recipes this assembler can run, keyed by a stable recipe id.</summary>
    IReadOnlyDictionary<string, Recipe> GetRecipes();

    /// <summary>Queues a recipe; false when the assembler refused (for example a full queue).</summary>
    bool TryEnqueue(string recipeId, int runs);
}

/// <summary>Finds the assembler to use. Null when there is none.</summary>
public interface IAssemblerLocator
{
    /// <param name="neededItems">Item ids to produce, so the locator can prefer an assembler that makes them.</param>
    IAssemblerTarget? Find(IReadOnlyCollection<string> neededItems);
}

/// <summary>Player-visible feedback.</summary>
public interface INotifier
{
    void Info(string message);
}
