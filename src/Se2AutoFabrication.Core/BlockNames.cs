namespace Se2AutoFabrication.Core;

/// <summary>Block names as the player tells them apart. Game-independent.</summary>
public static class BlockNames
{
    /// <summary>
    /// The same names, in the same order, made distinct with as little change as possible: a unique
    /// name is kept; blocks that share one are numbered in order, "Smelter (1)", "Smelter (2)",
    /// skipping any number that would repeat a name another block already has.
    /// </summary>
    /// <param name="names">The name the player sees for each block.</param>
    public static IReadOnlyList<string> Distinct(IReadOnlyList<string> names)
    {
        var shared = names.GroupBy(n => n, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.Ordinal);
        var taken = names.Where(n => !shared.Contains(n)).ToHashSet(StringComparer.Ordinal);
        var next = new Dictionary<string, int>(StringComparer.Ordinal);
        var result = new List<string>(names.Count);
        foreach (var name in names)
        {
            if (!shared.Contains(name))
            {
                result.Add(name);
                continue;
            }
            string numbered;
            var n = next.GetValueOrDefault(name);
            do numbered = $"{name} ({++n})";
            while (!taken.Add(numbered));
            next[name] = n;
            result.Add(numbered);
        }
        return result;
    }
}
