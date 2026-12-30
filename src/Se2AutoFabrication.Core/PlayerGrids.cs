namespace Se2AutoFabrication.Core;

/// <summary>Why <see cref="PlayerGrids.Choose"/> returned the grids it did.</summary>
public enum PlayerGridStatus
{
    /// <summary>At least one grid the player is on, in or aiming at (or one connected to it) is the player's.</summary>
    Found,

    /// <summary>The player is not on, in or aiming at any grid.</summary>
    NoGrid,

    /// <summary>The player is on, in or aiming at a grid, but neither it nor any grid connected to it is the player's.</summary>
    NotOwned,
}

/// <summary>The grids whose production blocks may receive the queue. Empty unless <see cref="Status"/> is Found.</summary>
public sealed record PlayerGridChoice<TGrid>(PlayerGridStatus Status, IReadOnlyList<TGrid> Grids);

/// <summary>Which grids belong to "the player's grid". Game-independent.</summary>
public static class PlayerGrids
{
    /// <summary>
    /// Takes the anchors (the grids the player is in, stands on or aims at) in priority order. The
    /// first anchor that, together with the grids connected to it, has at least one grid the player
    /// owns wins, and only its owned grids are returned: the anchor first, then the connected ones,
    /// each once. Null anchors (nothing of that kind) are skipped.
    /// </summary>
    /// <param name="anchors">Candidate grids in priority order; null where there is none.</param>
    /// <param name="connected">Grids linked to a grid (subgrids, docked grids). May or may not list the grid itself.</param>
    /// <param name="isPlayers">True for a grid the player owns.</param>
    public static PlayerGridChoice<TGrid> Choose<TGrid>(
        IEnumerable<TGrid?> anchors,
        Func<TGrid, IEnumerable<TGrid>> connected,
        Func<TGrid, bool> isPlayers)
        where TGrid : class
    {
        var sawGrid = false;
        var tried = new HashSet<TGrid>();
        foreach (var anchor in anchors)
        {
            if (anchor is null || !tried.Add(anchor)) continue;
            sawGrid = true;

            var group = new List<TGrid> { anchor };
            group.AddRange(connected(anchor));
            var owned = group.Distinct().Where(isPlayers).ToList();
            if (owned.Count > 0) return new PlayerGridChoice<TGrid>(PlayerGridStatus.Found, owned);
        }
        return new PlayerGridChoice<TGrid>(sawGrid ? PlayerGridStatus.NotOwned : PlayerGridStatus.NoGrid, []);
    }
}
