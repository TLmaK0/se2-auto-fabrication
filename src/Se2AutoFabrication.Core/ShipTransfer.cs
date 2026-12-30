namespace Se2AutoFabrication.Core;

/// <summary>
/// One Ctrl+F10 move, item id to amount each, positive amounts only. <c>Wanted</c> is what the ship
/// lacked before the move; of it, <c>Moved</c> arrived, <c>MissingInBase</c> is held by no reachable
/// source, and <c>NoRoom</c> was in a reachable source but did not fit in the ship.
/// </summary>
public sealed record TransferOutcome(
    IReadOnlyDictionary<string, int> Wanted,
    IReadOnlyDictionary<string, int> Moved,
    IReadOnlyDictionary<string, int> MissingInBase,
    IReadOnlyDictionary<string, int> NoRoom);

/// <summary>
/// Moves the components a ship lacks from the inventories it reaches into its own. Game-independent:
/// which sources a target reaches, how much a source holds and the move itself are the caller's (in
/// game: the conveyor system's reachable inventories and InventoryComponent.TransferByDef).
/// </summary>
public static class ShipTransfer
{
    /// <summary>Needed minus what the ship already holds, floored at 0; so a second press moves only what is still missing.</summary>
    /// <param name="needed">Item id to amount the memorized target needs now.</param>
    /// <param name="inShip">Item id to amount already in the ship.</param>
    public static Dictionary<string, int> Wanted(
        IReadOnlyDictionary<string, int> needed, IReadOnlyDictionary<string, int> inShip) =>
        StockCheck.Missing(needed, new Dictionary<string, int>(), inShip).Missing;

    /// <summary>
    /// For each wanted item, fills the targets in order, each from the sources it reaches in the order
    /// given, never asking a source for more than is still wanted or than it holds. A target that takes
    /// less than asked is full for that item, and the next target is tried. Partial moves are kept.
    /// </summary>
    /// <param name="wanted">Item id to amount still wanted (see <see cref="Wanted"/>).</param>
    /// <param name="targets">The ship's inventories, in the order they are filled.</param>
    /// <param name="sources">The sources a target reaches that may give the item, most preferred first.</param>
    /// <param name="available">How much of the item a source holds; asked once per source and item.</param>
    /// <param name="transfer">Moves up to the amount of the item from a source to a target; returns the amount moved.</param>
    public static TransferOutcome Move<TTarget, TSource>(
        IReadOnlyDictionary<string, int> wanted,
        IReadOnlyList<TTarget> targets,
        Func<TTarget, string, IEnumerable<TSource>> sources,
        Func<TSource, string, int> available,
        Func<TSource, TTarget, string, int, int> transfer)
        where TSource : notnull
    {
        var want = new Dictionary<string, int>();
        var moved = new Dictionary<string, int>();
        var missing = new Dictionary<string, int>();
        var noRoom = new Dictionary<string, int>();
        foreach (var (item, amount) in wanted)
        {
            if (amount <= 0) continue;
            want[item] = amount;
            var remaining = amount;
            var left = new Dictionary<TSource, int>();
            foreach (var target in targets)
            {
                if (remaining == 0) break;
                foreach (var source in sources(target, item))
                {
                    if (!left.TryGetValue(source, out var holds))
                        left[source] = holds = Math.Max(0, available(source, item));
                    var ask = Math.Min(remaining, holds);
                    if (ask == 0) continue;
                    var got = Math.Clamp(transfer(source, target, item, ask), 0, ask);
                    left[source] = holds - got;
                    remaining -= got;
                    if (got < ask || remaining == 0) break; // this target is full for the item, or done
                }
            }
            if (amount > remaining) moved[item] = amount - remaining;
            if (remaining == 0) continue;
            var unused = (int)Math.Min(remaining, left.Values.Sum(v => (long)v));
            if (remaining > unused) missing[item] = remaining - unused;
            if (unused > 0) noRoom[item] = unused;
        }
        return new TransferOutcome(want, moved, missing, noRoom);
    }

    /// <summary>
    /// "Moved to 'ExampleShip': Steel Plate 120/161. Missing in base: Motor x4. No room: Glass x3." Moved is
    /// shown over wanted; each part only when it has something.
    /// </summary>
    /// <param name="ship">The ship's display name.</param>
    /// <param name="outcome">The result of <see cref="Move"/>.</param>
    /// <param name="displayName">The name the player sees for an item id.</param>
    public static string Format(string ship, TransferOutcome outcome, Func<string, string> displayName)
    {
        var moved = string.Join(", ", outcome.Moved
            .Select(kv => $"{displayName(kv.Key)} {kv.Value}/{outcome.Wanted.GetValueOrDefault(kv.Key, kv.Value)}")
            .OrderBy(s => s, StringComparer.Ordinal));
        var missing = ItemList.Format(outcome.MissingInBase, displayName);
        var noRoom = ItemList.Format(outcome.NoRoom, displayName);
        return (moved.Length > 0 ? $"Moved to '{ship}': {moved}." : $"Nothing moved to '{ship}'.")
            + (missing.Length > 0 ? $" Missing in base: {missing}." : "")
            + (noRoom.Length > 0 ? $" No room: {noRoom}." : "");
    }
}
