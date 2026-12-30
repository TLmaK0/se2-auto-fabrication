namespace Se2AutoFabrication.Core;

/// <summary>Why <see cref="PlayerGrids.ForAimed"/> returned the grids it did.</summary>
public enum PlayerGridStatus
{
    /// <summary>The aimed grid is the player's.</summary>
    Found,

    /// <summary>The player aims at no real grid.</summary>
    NoGrid,

    /// <summary>The player aims at a grid that is not theirs.</summary>
    NotOwned,
}

/// <summary>The grids whose production blocks may receive the queue. Empty unless <see cref="Status"/> is Found.</summary>
public sealed record PlayerGridChoice<TGrid>(PlayerGridStatus Status, IReadOnlyList<TGrid> Grids);

/// <summary>Which grids receive the queue. Game-independent. Grids are never guessed by proximity.</summary>
public static class PlayerGrids
{
    /// <summary>
    /// The grid the player aims at, only when the player owns it, then the grids connected to it that
    /// the player owns too, each once. A grid of someone else is never used, even when one of the
    /// player's grids is docked to it.
    /// </summary>
    /// <param name="aimed">The aimed real grid; null when none.</param>
    /// <param name="connected">Grids linked to a grid (subgrids, docked grids). May or may not list the grid itself.</param>
    /// <param name="isPlayers">True for a grid the player owns.</param>
    public static PlayerGridChoice<TGrid> ForAimed<TGrid>(
        TGrid? aimed,
        Func<TGrid, IEnumerable<TGrid>> connected,
        Func<TGrid, bool> isPlayers)
        where TGrid : class
    {
        if (aimed is null) return new PlayerGridChoice<TGrid>(PlayerGridStatus.NoGrid, []);
        if (!isPlayers(aimed)) return new PlayerGridChoice<TGrid>(PlayerGridStatus.NotOwned, []);
        var grids = new List<TGrid> { aimed };
        grids.AddRange(connected(aimed).Where(isPlayers));
        return new PlayerGridChoice<TGrid>(PlayerGridStatus.Found, grids.Distinct().ToList());
    }
}
