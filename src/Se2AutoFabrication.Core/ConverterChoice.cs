namespace Se2AutoFabrication.Core;

/// <summary>
/// Which items each converter gets, index-aligned with the converters passed to
/// <see cref="ConverterChoice.Assign"/>, and the needed items no converter can make.
/// </summary>
public sealed record ConverterAssignment(
    IReadOnlyList<Dictionary<string, int>> ItemsPerConverter,
    Dictionary<string, int> Unmakeable);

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
    /// one that can make the most of the needed items wins (so an order stays together), then the
    /// first in the list.
    /// </summary>
    /// <param name="totals">Item id to amount needed. Non-positive amounts are ignored.</param>
    /// <param name="converters">Each converter's recipes, recipe id to recipe.</param>
    /// <param name="isRawMaterial">True for an item id that is a raw material.</param>
    public static ConverterAssignment Assign(
        IReadOnlyDictionary<string, int> totals,
        IReadOnlyList<IReadOnlyDictionary<string, Recipe>> converters,
        Func<string, bool> isRawMaterial)
    {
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
        foreach (var (item, amount) in needed)
        {
            var best = -1;
            for (var i = 0; i < converters.Count; i++)
            {
                if (!makes[i].Contains(item)) continue;
                if (best < 0 || Better(i, best)) best = i;
            }
            if (best < 0) unmakeable[item] = amount;
            else perConverter[best][item] = amount;
        }
        return new ConverterAssignment(perConverter, unmakeable);

        bool Better(int a, int b) =>
            isAssembler[a] != isAssembler[b] ? isAssembler[a] : coverage[a] > coverage[b];
    }
}
