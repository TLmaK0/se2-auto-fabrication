namespace Se2AutoFabrication.Core;

/// <summary>Item amounts as the player reads them. Game-independent.</summary>
public static class ItemList
{
    /// <summary>"Glass x5, Wire x2": display names with amounts, sorted by name. Empty when there is nothing.</summary>
    /// <param name="items">Item id to amount.</param>
    /// <param name="displayName">The name the player sees for an item id.</param>
    public static string Format(IEnumerable<KeyValuePair<string, int>> items, Func<string, string> displayName) =>
        string.Join(", ", items
            .Select(kv => $"{displayName(kv.Key)} x{kv.Value}")
            .OrderBy(s => s, StringComparer.Ordinal));

    /// <summary>The needed items (with their needed amounts) that a recipe produces.</summary>
    /// <param name="recipe">The recipe.</param>
    /// <param name="needed">Item id to amount needed.</param>
    public static Dictionary<string, int> MadeBy(Recipe recipe, IReadOnlyDictionary<string, int> needed) =>
        recipe.Outputs
            .Where(o => o.Value > 0 && needed.ContainsKey(o.Key))
            .ToDictionary(o => o.Key, o => needed[o.Key]);
}
