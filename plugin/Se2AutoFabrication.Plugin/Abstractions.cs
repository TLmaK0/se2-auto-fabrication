using Se2AutoFabrication.Core;

namespace Se2AutoFabrication.Plugin;

// Game-free seams. Everything behind these interfaces is a game call (see GameAdapter.cs);
// everything in front of them is Core logic, so it can be tested without the game.

/// <summary>Reads the loaded grid.</summary>
public interface IGridReader
{
    /// <summary>Block id to how many of that block the grid has.</summary>
    IReadOnlyDictionary<string, int> CountBlocks();

    /// <summary>Block id to its components (component id to amount), for the given block ids.</summary>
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

/// <summary>Finds the assembler to use (selected or aimed at). Null when there is none.</summary>
public interface IAssemblerLocator
{
    IAssemblerTarget? Find();
}

/// <summary>Player-visible feedback.</summary>
public interface INotifier
{
    void Info(string message);
}
