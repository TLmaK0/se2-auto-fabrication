using Se2AutoFabrication.Core;

namespace Se2AutoFabrication.Plugin;

/// <summary>Outcome of one run; <c>Message</c> is what the player is shown.</summary>
public sealed record FabricationResult(
    string Message,
    TopLevelPlan? Plan,
    IReadOnlyList<string> Refused);

/// <summary>
/// Blueprint to component totals to assembler queue. Game-free.
/// Only the components the blueprint needs are queued (<see cref="RecipeExpander.TopLevel"/>): an SE2
/// converter requests the intermediates of its queued recipes from connected converters itself
/// (ItemConverterComponent.UpdateChildRequests), so queuing them here would double them.
/// </summary>
public sealed class FabricationService(
    IBlueprintSource blueprint,
    IBlockCatalog catalog,
    IAssemblerLocator locator,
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

        var assembler = locator.Find(totals.Keys);
        if (assembler is null)
            return Done("No assembler found.", null, []);

        TopLevelPlan plan;
        try
        {
            plan = RecipeExpander.TopLevel(totals, assembler.GetRecipes());
        }
        catch (InvalidOperationException e)
        {
            return Done($"Cannot build a plan: {e.Message}", null, []);
        }

        var refused = new List<string>();
        var queued = 0;
        foreach (var run in plan.Runs.Where(r => r.Runs > 0))
        {
            if (assembler.TryEnqueue(run.RecipeId, run.Runs)) queued++;
            else refused.Add(run.RecipeId);
        }

        var message = $"Queued {queued} recipe(s) for {blueprint.Name} on {assembler.Name}."
            + (refused.Count > 0 ? $" Refused: {string.Join(", ", refused)}." : "")
            + (plan.Unproducible.Count > 0 ? $" {plan.Unproducible.Count} component(s) this assembler cannot make." : "");
        return Done(message, plan, refused);
    }

    private FabricationResult Done(string message, TopLevelPlan? plan, IReadOnlyList<string> refused)
    {
        notifier.Info(message);
        return new FabricationResult(message, plan, refused);
    }
}
