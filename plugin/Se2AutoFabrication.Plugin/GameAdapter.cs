using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.VRage.Library.Diagnostics;
using Se2AutoFabrication.Core;

namespace Se2AutoFabrication.Plugin;

// The ONLY file that talks to the game. Nothing here has been compiled or run: the game DLLs were
// not available when it was written. Every call is marked UNVERIFIED with where the claim came from.
// Sources (MIT, viligante8/SpaceEngineers2BuildPlanner):
//   [API]  https://github.com/viligante8/SpaceEngineers2BuildPlanner/blob/main/notes/build-planner-api.md
//   [PROD] https://github.com/viligante8/SpaceEngineers2BuildPlanner/blob/main/BuildPlanner/src/ComponentProduction.cs
//   [INV]  https://github.com/viligante8/SpaceEngineers2BuildPlanner/blob/main/BuildPlanner/src/InventorySources.cs

/// <summary>Reads blocks and block costs from the grid the player is on.</summary>
internal sealed class GameGridReader(object grid) : IGridReader
{
    // Block id to definition, filled by CountBlocks and read by GetBlockCosts.
    private readonly Dictionary<string, object> _definitions = [];

    public IReadOnlyDictionary<string, int> CountBlocks()
    {
        var counts = new Dictionary<string, int>();
        // UNVERIFIED: CubeGridComponent.VisitAllBlocksWithComponent<CubeBlockComponent>(...) exists, and its
        //   callback shape. Named in the task brief only; no signature was read.
        //   https://github.com/viligante8/SpaceEngineers2BuildPlanner/blob/main/notes/build-planner-api.md
        // UNVERIFIED: CubeBlockComponent.Definition is a public CubeBlockDefinition.
        //   https://github.com/viligante8/SpaceEngineers2BuildPlanner/blob/main/BuildPlanner/src/IntegrityToolAccess.cs
        // UNVERIFIED: the definition has a stable string id (assumed Definition.Id.ToString()).
        // Intended shape:
        //   cubeGrid.VisitAllBlocksWithComponent<CubeBlockComponent>(block =>
        //   {
        //       var def = block.Definition; var id = def.Id.ToString();
        //       _definitions[id] = def; counts[id] = counts.GetValueOrDefault(id) + 1;
        //   });
        throw new NotImplementedException("Wire up VisitAllBlocksWithComponent on a machine with the game DLLs.");
    }

    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> GetBlockCosts(IEnumerable<string> blockIds)
    {
        var costs = new Dictionary<string, IReadOnlyDictionary<string, int>>();
        foreach (var id in blockIds)
        {
            // UNVERIFIED: CubeBlockDefinition.Items is the full component list needed to build the block
            //   (not Recipe.CriticalItems, which is a proportion), as ItemAmount { Item, Amount }.
            //   https://github.com/viligante8/SpaceEngineers2BuildPlanner/blob/main/BuildPlanner/src/BuildPlannerQueue.cs
            // UNVERIFIED: ItemAmount.Amount is a FixedPoint convertible with (int); Item.Id as a string key.
            _ = _definitions[id];
            throw new NotImplementedException("Map CubeBlockDefinition.Items to component id and amount.");
        }
        return costs;
    }
}

/// <summary>An assembler the player selected or aims at.</summary>
internal sealed class GameAssembler(ItemConverterComponent converter, string name) : IAssemblerTarget
{
    // Recipe id to the game's recipe object, filled by GetRecipes.
    private readonly Dictionary<string, object> _recipes = [];

    public string Name => name;

    public IReadOnlyDictionary<string, Recipe> GetRecipes()
    {
        var result = new Dictionary<string, Recipe>();
        // UNVERIFIED: converter.Definition.RecipeDefinitions is a ListDictionaryReader of category to
        //   ListReader<ItemRecipesDefinition>; each has .Recipes (ImmutableArray<ItemRecipeDefinition>); both
        //   readers are value types. Walk is the one the engine uses for CanProduceItem.
        //   [API] section "Item -> recipe"
        // UNVERIFIED: ItemRecipeDefinition.Inputs / Outputs are ImmutableArray<ItemAmount>; TimeToConvert is
        //   the per-run duration (unit and type unknown).  [API]
        // UNVERIFIED: a stable recipe id (none read). Plan: key by the first output item id plus index.
        // Intended: fill _recipes[id] = recipe and result[id] = new Recipe(inputs, outputs, seconds).
        _ = _recipes;
        throw new NotImplementedException("Map ItemRecipeDefinition to Core Recipe.");
    }

    public bool TryEnqueue(string recipeId, int runs)
    {
        try
        {
            // UNVERIFIED: ItemConverterComponent.TryEnqueueRecipe(ItemRecipeDefinition, int) is public and
            //   returns false only when the queue is full; safe to call on the server session.  [API] "The API"
            //   Called by [PROD] as converter.TryEnqueueRecipe(recipe, runs).
            // return converter.TryEnqueueRecipe((ItemRecipeDefinition)_recipes[recipeId], runs);
            _ = (converter, _recipes[recipeId], runs);
            throw new NotImplementedException("Call TryEnqueueRecipe once ItemRecipeDefinition is wired.");
        }
        catch (NotImplementedException)
        {
            throw;
        }
        catch (Exception e)
        {
            // UNVERIFIED: Log.Default.WriteLine(LogSeverity, string) exists (taken from the template's Plugin.cs).
            //   https://github.com/CometWorks/client2-plugin-template/blob/main/ClientPlugin/Plugin.cs
            Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] enqueue failed: {e}");
            return false;
        }
    }
}

/// <summary>Finds the assembler and the grid from the session.</summary>
internal sealed class GameAssemblerLocator : IAssemblerLocator
{
    public IAssemblerTarget? Find()
    {
        // UNVERIFIED: how to get the aimed-at or selected block's entity from the server character's
        //   interaction provider, and entity.TryGet<ItemConverterComponent>() on it. Client entities do NOT
        //   carry simulation components; the lookup must start from the server entity.
        //   [INV] CollectConvertersFrom, and client-server-split.md in the same repo.
        throw new NotImplementedException("Resolve the aimed assembler on the server session.");
    }
}

/// <summary>Shows a toast and logs.</summary>
internal sealed class GameNotifier(Action<string> show) : INotifier
{
    public void Info(string message)
    {
        // UNVERIFIED: see HotkeyPatch for the notification API.
        Log.Default.WriteLine($"[{Plugin.Name}] {message}");
        show(message);
    }
}
