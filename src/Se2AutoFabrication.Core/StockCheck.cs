namespace Se2AutoFabrication.Core;

/// <summary>
/// What is still to be made, and how much of each needed item is already queued or in stock
/// (capped at the needed amount). Both hold positive amounts only.
/// </summary>
public sealed record Shortfall(Dictionary<string, int> Missing, Dictionary<string, int> Covered);

/// <summary>Needed items minus what is already queued or stored. Game-independent.</summary>
public static class StockCheck
{
    /// <summary>
    /// For each needed item: missing = needed - queued - in stock, floored at 0. Pressing the hotkey
    /// again after a full queue therefore finds nothing missing. Items that are not needed are ignored,
    /// and non-positive amounts count as none.
    /// </summary>
    /// <param name="needed">Item id to amount the blueprint needs.</param>
    /// <param name="queued">Item id to amount the production queues will still make.</param>
    /// <param name="inStock">Item id to amount already stored.</param>
    public static Shortfall Missing(
        IReadOnlyDictionary<string, int> needed,
        IReadOnlyDictionary<string, int> queued,
        IReadOnlyDictionary<string, int> inStock)
    {
        var missing = new Dictionary<string, int>();
        var covered = new Dictionary<string, int>();
        foreach (var (item, amount) in needed)
        {
            if (amount <= 0) continue;
            var have = (long)Math.Max(0, queued.GetValueOrDefault(item)) + Math.Max(0, inStock.GetValueOrDefault(item));
            var used = (int)Math.Min(amount, have);
            if (used > 0) covered[item] = used;
            if (amount > used) missing[item] = amount - used;
        }
        return new Shortfall(missing, covered);
    }

    /// <summary>What queue entries will still produce: each recipe's outputs times its remaining runs, summed.</summary>
    /// <param name="queue">Per entry, the recipe's outputs (item id to amount per run) and the runs left.</param>
    public static Dictionary<string, int> Produced(
        IEnumerable<(IReadOnlyDictionary<string, int> Outputs, int Runs)> queue)
    {
        var result = new Dictionary<string, int>();
        foreach (var (outputs, runs) in queue)
        {
            if (runs <= 0) continue;
            foreach (var (item, perRun) in outputs)
                if (perRun > 0)
                    result[item] = result.GetValueOrDefault(item) + perRun * runs;
        }
        return result;
    }

    /// <summary>"Motor 10/10, Steel Plate 120/161": covered over needed, by display name. Empty when nothing is covered.</summary>
    /// <param name="check">The result of <see cref="Missing"/>.</param>
    /// <param name="needed">The needed amounts passed to <see cref="Missing"/>.</param>
    /// <param name="displayName">The name the player sees for an item id.</param>
    public static string FormatCovered(
        Shortfall check, IReadOnlyDictionary<string, int> needed, Func<string, string> displayName) =>
        string.Join(", ", check.Covered
            .Select(kv => $"{displayName(kv.Key)} {kv.Value}/{needed[kv.Key]}")
            .OrderBy(s => s, StringComparer.Ordinal));
}
