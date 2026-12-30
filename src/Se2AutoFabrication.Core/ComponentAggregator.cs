namespace Se2AutoFabrication.Core;

/// <summary>Totals the components needed to build a set of blocks. Game-independent.</summary>
public static class ComponentAggregator
{
    /// <param name="blockCounts">Block id to how many of that block the blueprint has.</param>
    /// <param name="blockCosts">Block id to its components (component id to amount).</param>
    /// <exception cref="KeyNotFoundException">A block has no known cost; never skipped silently.</exception>
    public static Dictionary<string, int> Aggregate(
        IReadOnlyDictionary<string, int> blockCounts,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> blockCosts)
    {
        var totals = new Dictionary<string, int>();
        foreach (var (block, count) in blockCounts)
        {
            if (!blockCosts.TryGetValue(block, out var cost))
                throw new KeyNotFoundException($"No component cost known for block '{block}'.");
            foreach (var (component, amount) in cost)
                totals[component] = totals.GetValueOrDefault(component) + amount * count;
        }
        return totals;
    }
}
