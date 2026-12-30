using Se2AutoFabrication.Core;

namespace Se2AutoFabrication.Plugin;

/// <summary>Outcome of one run; <c>Message</c> is what the player is shown.</summary>
public sealed record FabricationResult(
    string Message,
    ConverterAssignment? Assignment,
    IReadOnlyList<string> Refused);

/// <summary>
/// Blueprint to component totals to converter queues. Game-free.
/// Each component goes to a converter that can make it, assemblers first (<see cref="ConverterChoice"/>).
/// Only the components the blueprint needs are queued (<see cref="RecipeExpander.TopLevel"/>): an SE2
/// converter requests the intermediates of its queued recipes from connected converters itself
/// (ItemConverterComponent.UpdateChildRequests), so queuing them here would double them.
/// </summary>
public sealed class FabricationService(
    IBlueprintSource blueprint,
    IBlockCatalog catalog,
    IItemCatalog items,
    IConverterLocator locator,
    INotifier notifier)
{
    public FabricationResult Run()
    {
        var counts = blueprint.CountBlocks();
        if (counts is null)
            return Done("No blueprint loaded.", null, []);
        if (counts.Count == 0)
            return Done($"Blueprint {blueprint.Name} has no blocks.", null, []);

        Dictionary<string, int> totals;
        try
        {
            totals = ComponentAggregator.Aggregate(counts, catalog.GetBlockCosts(counts.Keys));
        }
        catch (KeyNotFoundException e)
        {
            return Done($"Cannot read blueprint {blueprint.Name}: {e.Message}", null, []);
        }

        var search = locator.FindAll();
        var converters = search.Converters;
        if (converters.Count == 0)
            return Done(search.WhyNone ?? "No production block found; nothing queued.", null, []);

        var recipes = converters.Select(c => c.GetRecipes()).ToList();
        var assignment = ConverterChoice.Assign(totals, recipes, items.IsRawMaterial);

        var plans = new List<(IConverterTarget Converter, TopLevelPlan Plan)>();
        try
        {
            for (var i = 0; i < converters.Count; i++)
                if (assignment.ItemsPerConverter[i].Count > 0)
                    plans.Add((converters[i], RecipeExpander.TopLevel(assignment.ItemsPerConverter[i], recipes[i])));
        }
        catch (InvalidOperationException e)
        {
            return Done($"Cannot build a plan: {e.Message}", assignment, []);
        }

        var refused = new List<string>();
        var queued = new List<string>();
        var total = 0;
        foreach (var (converter, plan) in plans)
        {
            var count = 0;
            foreach (var run in plan.Runs.Where(r => r.Runs > 0))
            {
                if (converter.TryEnqueue(run.RecipeId, run.Runs)) count++;
                else refused.Add(run.RecipeId);
            }
            if (count > 0) queued.Add($"{count} on {converter.Name}");
            total += count;
        }

        var unmakeable = assignment.Unmakeable
            .Select(kv => $"{items.DisplayName(kv.Key)} x{kv.Value}")
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToList();
        var message = $"Queued {total} recipe(s) for {blueprint.Name}"
            + (queued.Count > 0 ? $": {string.Join(", ", queued)}." : ".")
            + (refused.Count > 0 ? $" Refused: {string.Join(", ", refused)}." : "")
            + (unmakeable.Count > 0 ? $" No production block can make: {string.Join(", ", unmakeable)}." : "");
        return Done(message, assignment, refused);
    }

    private FabricationResult Done(string message, ConverterAssignment? assignment, IReadOnlyList<string> refused)
    {
        notifier.Info(message);
        return new FabricationResult(message, assignment, refused);
    }
}
