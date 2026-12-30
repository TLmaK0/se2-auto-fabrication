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
        var unfinished = blueprint.Unfinished();
        if (counts.Count == 0 && unfinished is null)
            return Done($"Blueprint {blueprint.Name} has no blocks.", null, []);

        Dictionary<string, int> totals;
        try
        {
            totals = RemainingWork.Needed(counts, catalog.GetBlockCosts(counts.Keys), unfinished ?? []);
        }
        catch (KeyNotFoundException e)
        {
            return Done($"Cannot read blueprint {blueprint.Name}: {e.Message}", null, []);
        }

        // A placed blueprint: say first how much it still lacks, before what is queued for it.
        var headline = "";
        if (unfinished is not null)
        {
            headline = RemainingWork.Headline(blueprint.Name, totals);
            if (totals.Count == 0)
                return Done(headline, null, []);
            headline += ". ";
        }

        var search = locator.FindAll();
        var converters = search.Converters;
        if (converters.Count == 0)
            return Done(headline + (search.WhyNone ?? "No production block found; nothing queued."), null, []);

        var queuedItems = new Dictionary<string, int>();
        foreach (var converter in converters)
            foreach (var (item, amount) in converter.Queued())
                queuedItems[item] = queuedItems.GetValueOrDefault(item) + amount;
        var check = StockCheck.Missing(totals, queuedItems, search.InStock ?? new Dictionary<string, int>());
        var covered = StockCheck.FormatCovered(check, totals, items.DisplayName);
        if (check.Missing.Count == 0)
            return Done($"{headline}Nothing missing for {blueprint.Name}; nothing queued. Already have or queued: {covered}.", null, []);

        var recipes = converters.Select(c => c.GetRecipes()).ToList();
        var freeSlots = converters.Select(c => c.FreeQueueSlots).ToList();
        var assignment = ConverterChoice.Assign(check.Missing, recipes, items.IsRawMaterial, freeSlots);

        var plans = new List<int>();
        var plan = new TopLevelPlan[converters.Count];
        try
        {
            for (var i = 0; i < converters.Count; i++)
                if (assignment.ItemsPerConverter[i].Count > 0)
                {
                    plan[i] = RecipeExpander.TopLevel(assignment.ItemsPerConverter[i], recipes[i]);
                    plans.Add(i);
                }
        }
        catch (InvalidOperationException e)
        {
            return Done($"{headline}Cannot build a plan: {e.Message}", assignment, []);
        }

        var refused = new List<string>();
        var queued = new List<string>();
        var total = 0;
        foreach (var i in plans)
        {
            var converter = converters[i];
            var count = 0;
            var refusedHere = new Dictionary<string, int>();
            foreach (var run in plan[i].Runs.Where(r => r.Runs > 0))
            {
                if (converter.TryEnqueue(run.RecipeId, run.Runs)) count++;
                else
                    foreach (var (item, amount) in ItemList.MadeBy(recipes[i][run.RecipeId], assignment.ItemsPerConverter[i]))
                        refusedHere[item] = amount;
            }
            if (count > 0) queued.Add($"{count} on {converter.Name}");
            if (refusedHere.Count > 0)
                refused.Add($"{ItemList.Format(refusedHere, items.DisplayName)} by {converter.Name} (queue full)");
            total += count;
        }

        var unmakeable = ItemList.Format(assignment.Unmakeable, items.DisplayName);
        var noSpace = ItemList.Format(assignment.NoQueueSpace, items.DisplayName);
        var message = $"{headline}Queued {total} recipe(s) for {blueprint.Name}"
            + (queued.Count > 0 ? $": {string.Join(", ", queued)}." : ".")
            + (covered.Length > 0 ? $" Already have or queued: {covered}." : "")
            + (refused.Count > 0 ? $" Refused: {string.Join("; ", refused)}." : "")
            + (noSpace.Length > 0 ? $" Not queued, every block that makes them has a full queue: {noSpace}." : "")
            + (unmakeable.Length > 0 ? $" No production block can make: {unmakeable}." : "");
        return Done(message, assignment, refused);
    }

    private FabricationResult Done(string message, ConverterAssignment? assignment, IReadOnlyList<string> refused)
    {
        notifier.Info(message);
        return new FabricationResult(message, assignment, refused);
    }
}
