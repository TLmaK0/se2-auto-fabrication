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
    /// <summary>
    /// Fallback when the player is not in, on or aiming at any grid: the nearest grid the player owns
    /// within <paramref name="maxDistance"/>, whose owned group (it plus its connected grids) has a
    /// production block, and that group's owned grids, nearest grid first. Grids of others are never
    /// chosen, and nothing farther than the limit is, so a queue never lands on a far-away ship.
    /// NoGrid when no grid qualifies.
    /// </summary>
    /// <param name="grids">Candidate grids with their distance to the player (or to what they aim at).</param>
    /// <param name="hasProduction">True for a grid with at least one production block on it.</param>
    public static PlayerGridChoice<TGrid> Nearest<TGrid>(
        IEnumerable<(TGrid Grid, double Distance)> grids,
        double maxDistance,
        Func<TGrid, IEnumerable<TGrid>> connected,
        Func<TGrid, bool> isPlayers,
        Func<TGrid, bool> hasProduction)
        where TGrid : class
    {
        foreach (var (grid, _) in grids.Where(g => g.Distance <= maxDistance && isPlayers(g.Grid)).OrderBy(g => g.Distance))
        {
            var group = new List<TGrid> { grid };
            group.AddRange(connected(grid));
            var owned = group.Distinct().Where(isPlayers).ToList();
            if (owned.Any(hasProduction)) return new PlayerGridChoice<TGrid>(PlayerGridStatus.Found, owned);
        }
        return new PlayerGridChoice<TGrid>(PlayerGridStatus.NoGrid, []);
    }

    /// <summary>
    /// The grids for an aimed projection, the first that has a production block of: the grid the
    /// projection is attached to (<paramref name="parent"/>, null when free) with its connected owned
    /// grids; the player's own grids as <see cref="Choose"/> finds them from <paramref name="anchors"/>;
    /// the nearest owned grids (<see cref="Nearest"/>). When none has one, what <see cref="Choose"/>
    /// found, so the player is told which grid lacks a production block, or why there is no grid.
    /// </summary>
    public static PlayerGridChoice<TGrid> ForProjection<TGrid>(
        TGrid? parent,
        IEnumerable<TGrid?> anchors,
        IEnumerable<(TGrid Grid, double Distance)> nearby,
        double maxDistance,
        Func<TGrid, IEnumerable<TGrid>> connected,
        Func<TGrid, bool> isPlayers,
        Func<TGrid, bool> hasProduction)
        where TGrid : class
    {
        if (parent is not null)
        {
            var attached = Nearest([(parent, 0d)], 0, connected, isPlayers, hasProduction);
            if (attached.Status == PlayerGridStatus.Found) return attached;
        }
        var own = Choose(anchors, connected, isPlayers);
        if (own.Status == PlayerGridStatus.Found && own.Grids.Any(hasProduction)) return own;
        var near = Nearest(nearby, maxDistance, connected, isPlayers, hasProduction);
        return near.Status == PlayerGridStatus.Found ? near : own;
    }
}
