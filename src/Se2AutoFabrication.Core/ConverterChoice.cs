namespace Se2AutoFabrication.Core;

/// <summary>
/// Which items each converter gets, index-aligned with the converters passed to
/// <see cref="ConverterChoice.Assign"/>, the needed items no converter can make, and the needed items
/// some converter can make but none of those has a free queue slot for.
/// </summary>
public sealed record ConverterAssignment(
    IReadOnlyList<Dictionary<string, int>> ItemsPerConverter,
    Dictionary<string, int> Unmakeable,
    Dictionary<string, int> NoQueueSpace);

/// <summary>Splits needed items across converters by what each can make. Game-independent.</summary>
public static class ConverterChoice
{
    /// <summary>
    /// An assembler builds items out of other made items: it has recipes, and none of them consumes a
    /// raw material. A converter that consumes raw materials (ore) is a smelter or a refinery.
    /// </summary>
    /// <param name="isRawMaterial">True for an item id that is a raw material (in game: an ore).</param>
    public static bool IsAssembler(IReadOnlyDictionary<string, Recipe> recipes, Func<string, bool> isRawMaterial) =>
        recipes.Count > 0 && recipes.Values.All(r => !r.Inputs.Keys.Any(isRawMaterial));

    /// <summary>
    /// Gives each needed item to one converter that can make it. Assemblers come first; a smelter or
    /// refinery gets an item only when no assembler can make it. Among converters of the same kind, the
    /// preferred one wins, then the one that can make the most of the needed items (so an order stays
    /// together), then the first in the list. A converter with no free queue slot left is skipped; each
    /// recipe a converter is given takes one slot, and items made by the same recipe share it.
    /// </summary>
    /// <param name="totals">Item id to amount needed. Non-positive amounts are ignored.</param>
    /// <param name="converters">Each converter's recipes, recipe id to recipe.</param>
    /// <param name="isRawMaterial">True for an item id that is a raw material.</param>
    /// <param name="freeSlots">
    /// Free queue slots per converter, index-aligned with <paramref name="converters"/>; null means
    /// unlimited. Items are then placed in item id order, so the outcome does not depend on input order.
    /// </param>
    /// <param name="preferred">
    /// Index of the converter the player aims at, or null. It wins over every other converter of the
    /// same kind that can make an item, but never over an assembler when it is a smelter or refinery.
    /// </param>
    /// <exception cref="ArgumentException"><paramref name="freeSlots"/> does not match the converters.</exception>
    public static ConverterAssignment Assign(
        IReadOnlyDictionary<string, int> totals,
        IReadOnlyList<IReadOnlyDictionary<string, Recipe>> converters,
        Func<string, bool> isRawMaterial,
        IReadOnlyList<int>? freeSlots = null,
        int? preferred = null)
    {
        if (freeSlots is not null && freeSlots.Count != converters.Count)
            throw new ArgumentException(
                $"{freeSlots.Count} free slot count(s) for {converters.Count} converter(s).", nameof(freeSlots));

        var needed = totals.Where(kv => kv.Value > 0).ToDictionary(kv => kv.Key, kv => kv.Value);
        var makes = converters
            .Select(recipes => recipes.Values
                .SelectMany(r => r.Outputs.Where(o => o.Value > 0).Select(o => o.Key))
                .ToHashSet())
            .ToList();
        var isAssembler = converters.Select(r => IsAssembler(r, isRawMaterial)).ToList();
        var coverage = makes.Select(m => needed.Keys.Count(m.Contains)).ToList();

        var perConverter = converters.Select(_ => new Dictionary<string, int>()).ToList();
        var unmakeable = new Dictionary<string, int>();
        var noQueueSpace = new Dictionary<string, int>();
        var usedRecipes = converters.Select(_ => new HashSet<string>()).ToList();
        foreach (var (item, amount) in needed.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            var best = -1;
            var anyMaker = false;
            for (var i = 0; i < converters.Count; i++)
            {
                if (!makes[i].Contains(item)) continue;
                anyMaker = true;
                if (!HasRoom(i, item)) continue;
                if (best < 0 || Better(i, best)) best = i;
            }
            if (best >= 0)
            {
                perConverter[best][item] = amount;
                usedRecipes[best].Add(RecipeFor(best, item));
            }
            else if (anyMaker) noQueueSpace[item] = amount;
            else unmakeable[item] = amount;
        }
        return new ConverterAssignment(perConverter, unmakeable, noQueueSpace);

        string RecipeFor(int converter, string item) =>
            converters[converter]
                .Where(kv => kv.Value.Outputs.TryGetValue(item, out var n) && n > 0)
                .Select(kv => kv.Key)
                .OrderBy(id => id, StringComparer.Ordinal)
                .First();

        bool HasRoom(int converter, string item) =>
            freeSlots is null
            || usedRecipes[converter].Contains(RecipeFor(converter, item))
            || usedRecipes[converter].Count < freeSlots[converter];

        bool Better(int a, int b) =>
            isAssembler[a] != isAssembler[b] ? isAssembler[a]
            : a == preferred || b == preferred ? a == preferred
            : coverage[a] > coverage[b];
    }
}
