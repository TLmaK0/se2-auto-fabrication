namespace Se2AutoFabrication.Core;

/// <summary>A production recipe. Game-independent.</summary>
/// <param name="Inputs">Item id to amount consumed per run.</param>
/// <param name="Outputs">Item id to amount produced per run.</param>
/// <param name="Seconds">Seconds one run takes, when known.</param>
public sealed record Recipe(
    IReadOnlyDictionary<string, int> Inputs,
    IReadOnlyDictionary<string, int> Outputs,
    double? Seconds = null);

/// <summary>How many times a recipe runs; <c>TotalSeconds</c> is null when the recipe has no duration.</summary>
public sealed record RecipeRun(string RecipeId, int Runs, double? TotalSeconds);

/// <summary>Runs in dependency order (inputs before the recipes that consume them) and raw materials needed.</summary>
public sealed record ProductionPlan(IReadOnlyList<RecipeRun> Runs, Dictionary<string, int> RawMaterials);

/// <summary>Runs to queue for the requested items only, and the requested items no recipe produces.</summary>
public sealed record TopLevelPlan(IReadOnlyList<RecipeRun> Runs, Dictionary<string, int> Unproducible);

/// <summary>Expands component totals into a production plan. Game-independent.</summary>
public static class RecipeExpander
{
    /// <param name="totals">Item id to amount needed, e.g. from <see cref="ComponentAggregator.Aggregate"/>.</param>
    /// <param name="recipes">Recipe id to recipe.</param>
    /// <exception cref="InvalidOperationException">Two recipes produce the same item, or recipes form a cycle.</exception>
    public static ProductionPlan Expand(
        IReadOnlyDictionary<string, int> totals,
        IReadOnlyDictionary<string, Recipe> recipes)
    {
        var producer = new Dictionary<string, string>();
        foreach (var (id, recipe) in recipes)
            foreach (var item in recipe.Outputs.Keys)
            {
                if (producer.TryGetValue(item, out var other))
                    throw new InvalidOperationException(
                        $"Item '{item}' is produced by more than one recipe ('{other}' and '{id}').");
                producer[item] = id;
            }

        // Depth-first post-order: a recipe appears after every recipe that produces one of its inputs.
        var order = new List<string>();
        var state = new Dictionary<string, bool>(); // false = in progress, true = done
        void Visit(string item)
        {
            if (!producer.TryGetValue(item, out var id)) return;
            if (state.TryGetValue(id, out var done))
            {
                if (!done) throw new InvalidOperationException($"Recipe cycle detected involving item '{item}'.");
                return;
            }
            state[id] = false;
            foreach (var input in recipes[id].Inputs.Keys) Visit(input);
            state[id] = true;
            order.Add(id);
        }
        foreach (var item in totals.Keys) Visit(item);

        // Consumers before producers, so each item's demand is complete before its recipe is sized.
        var demand = new Dictionary<string, int>(totals);
        var runsById = new Dictionary<string, int>();
        for (var i = order.Count - 1; i >= 0; i--)
        {
            var recipe = recipes[order[i]];
            var runs = 0;
            foreach (var (item, perRun) in recipe.Outputs)
                if (perRun > 0)
                    runs = Math.Max(runs, (demand.GetValueOrDefault(item) + perRun - 1) / perRun);
            runsById[order[i]] = runs;
            foreach (var (input, amount) in recipe.Inputs)
                demand[input] = demand.GetValueOrDefault(input) + amount * runs;
        }

        var plan = order
            .Select(id => new RecipeRun(id, runsById[id], recipes[id].Seconds * runsById[id]))
            .ToList();
        var raw = demand
            .Where(kv => !producer.ContainsKey(kv.Key) && kv.Value > 0)
            .ToDictionary(kv => kv.Key, kv => kv.Value);
        return new ProductionPlan(plan, raw);
    }

    /// <summary>
    /// Sizes only the recipes that directly produce a requested item, without expanding their inputs.
    /// Use this when the game cascades sub-recipes itself (SE2 converters request their own
    /// intermediates from connected converters), so queuing intermediates would double them.
    /// </summary>
    /// <param name="totals">Item id to amount needed.</param>
    /// <param name="recipes">Recipe id to recipe.</param>
    /// <exception cref="InvalidOperationException">Two recipes produce the same requested item.</exception>
    public static TopLevelPlan TopLevel(
        IReadOnlyDictionary<string, int> totals,
        IReadOnlyDictionary<string, Recipe> recipes)
    {
        var producer = new Dictionary<string, string>();
        foreach (var (id, recipe) in recipes)
            foreach (var (item, perRun) in recipe.Outputs)
            {
                if (perRun <= 0 || !totals.ContainsKey(item)) continue;
                if (producer.TryGetValue(item, out var other))
                    throw new InvalidOperationException(
                        $"Item '{item}' is produced by more than one recipe ('{other}' and '{id}').");
                producer[item] = id;
            }

        var runsById = new Dictionary<string, int>();
        var unproducible = new Dictionary<string, int>();
        foreach (var (item, amount) in totals)
        {
            if (amount <= 0) continue;
            if (!producer.TryGetValue(item, out var id))
            {
                unproducible[item] = amount;
                continue;
            }
            var perRun = recipes[id].Outputs[item];
            runsById[id] = Math.Max(runsById.GetValueOrDefault(id), (amount + perRun - 1) / perRun);
        }

        var runs = runsById
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new RecipeRun(kv.Key, kv.Value, recipes[kv.Key].Seconds * kv.Value))
            .ToList();
        return new TopLevelPlan(runs, unproducible);
    }
}
