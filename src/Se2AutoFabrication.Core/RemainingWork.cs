namespace Se2AutoFabrication.Core;

/// <summary>
/// A block that exists but is not finished (in game: below full build progress).
/// <paramref name="ToFinish"/> is item id to what takes it from its current progress to full;
/// <paramref name="Prepaid"/> is item id to what was already put into it towards that.
/// </summary>
public sealed record UnfinishedBlock(IReadOnlyDictionary<string, int> ToFinish, IReadOnlyDictionary<string, int> Prepaid);

/// <summary>What a placed, partly built blueprint still lacks. Game-independent.</summary>
public static class RemainingWork
{
    /// <summary>
    /// Item id to amount still needed: the full cost of every unbuilt block, plus, for every
    /// unfinished block, what finishes it minus what is prepaid (floored at 0 per item, so a
    /// surplus on one block never covers another). Only positive amounts are kept.
    /// </summary>
    /// <param name="unbuiltCounts">Block id to how many of that block are still only projected.</param>
    /// <param name="blockCosts">Block id to its full cost (item id to amount).</param>
    /// <param name="unfinished">The blocks that exist but are not finished.</param>
    /// <exception cref="KeyNotFoundException">An unbuilt block has no known cost; never skipped silently.</exception>
    public static Dictionary<string, int> Needed(
        IReadOnlyDictionary<string, int> unbuiltCounts,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> blockCosts,
        IEnumerable<UnfinishedBlock> unfinished)
    {
        var needed = ComponentAggregator.Aggregate(unbuiltCounts, blockCosts);
        foreach (var block in unfinished)
            foreach (var (item, amount) in block.ToFinish)
            {
                var left = amount - Math.Max(0, block.Prepaid.GetValueOrDefault(item));
                if (left > 0) needed[item] = needed.GetValueOrDefault(item) + left;
            }
        foreach (var item in needed.Where(kv => kv.Value <= 0).Select(kv => kv.Key).ToList())
            needed.Remove(item);
        return needed;
    }

    /// <summary>
    /// "'Rover' (projection you are aiming at): 11 components still missing", or, when nothing is
    /// missing, the whole "nothing queued" message.
    /// </summary>
    public static string Headline(string label, IReadOnlyDictionary<string, int> needed)
    {
        var total = needed.Values.Where(v => v > 0).Sum(v => (long)v);
        return total == 0
            ? $"{label}: nothing left to build; nothing queued."
            : $"{label}: {total} components still missing";
    }
}
