using Se2AutoFabrication.Core;

namespace Se2AutoFabrication.Plugin;

/// <summary>Outcome of one run; <c>Message</c> is what the player is shown.</summary>
public sealed record FabricationResult(
    string Message,
    ProductionPlan? Plan,
    IReadOnlyList<string> Refused);

/// <summary>Grid to component totals to production plan to assembler queue. Game-free.</summary>
public sealed class FabricationService(IGridReader grid, IAssemblerLocator locator, INotifier notifier)
{
    public FabricationResult Run()
    {
        var assembler = locator.Find();
        if (assembler is null)
            return Done("No assembler selected or aimed at.", null, []);

        var counts = grid.CountBlocks();
        if (counts.Count == 0)
            return Done("No blocks found on the grid.", null, []);

        ProductionPlan plan;
        try
        {
            var costs = grid.GetBlockCosts(counts.Keys);
            var totals = ComponentAggregator.Aggregate(counts, costs);
            plan = RecipeExpander.Expand(totals, assembler.GetRecipes());
        }
        catch (Exception e) when (e is KeyNotFoundException or InvalidOperationException)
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

        var raw = string.Join(", ", plan.RawMaterials.OrderBy(kv => kv.Key).Select(kv => $"{kv.Value} {kv.Key}"));
        var message = $"Queued {queued} recipe(s) on {assembler.Name}."
            + (refused.Count > 0 ? $" Refused: {string.Join(", ", refused)}." : "")
            + (raw.Length > 0 ? $" Raw materials needed: {raw}." : "");
        return Done(message, plan, refused);
    }

    private FabricationResult Done(string message, ProductionPlan? plan, IReadOnlyList<string> refused)
    {
        notifier.Info(message);
        return new FabricationResult(message, plan, refused);
    }
}
