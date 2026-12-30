namespace Se2AutoFabrication.Core;

/// <summary>
/// Which projection the player aims at, from the player's look ray. Game-independent.
/// In game a projection's ghost blocks have no collider, so the aim providers do not report them
/// when the player is empty-handed; the ray is cast against each projection's cells instead.
/// </summary>
public static class ProjectionAim
{
    /// <summary>
    /// The first distance along the ray, from <paramref name="enter"/> to <paramref name="exit"/> (where
    /// the ray is inside the projection's bounding box) in steps of <paramref name="step"/>, at which
    /// <paramref name="occupied"/> says a ghost block is. The exit point itself is tested. Null when none,
    /// or when the ray misses the box (exit before enter).
    /// </summary>
    public static double? FirstOccupied(double enter, double exit, double step, Func<double, bool> occupied)
    {
        if (exit < enter || step <= 0) return null;
        for (var t = enter; t < exit; t += step)
            if (occupied(t)) return t;
        return occupied(exit) ? exit : null;
    }

    /// <summary>
    /// The nearest projection hit by the ray, unless a real block the player aims at is nearer
    /// (<paramref name="realHit"/>, its distance along the same ray; null when none): then the player
    /// aims at the real block, and no projection is returned.
    /// </summary>
    public static T? Choose<T>(IEnumerable<(T Projection, double Distance)> ghostHits, double? realHit)
        where T : class
    {
        T? best = null;
        var bestDistance = double.PositiveInfinity;
        foreach (var (projection, distance) in ghostHits)
            if (distance < bestDistance)
            {
                best = projection;
                bestDistance = distance;
            }
        if (best is null) return null;
        return realHit is { } real && real < bestDistance ? null : best;
    }
}

/// <summary>How a projection the player aims at is named to the player. Game-independent.</summary>
public static class ProjectionLabel
{
    /// <summary>
    /// <paramref name="name"/> is the projection's own name (its blueprint grid's name), null or blank
    /// when it has none; <paramref name="parentName"/> is the grid it is attached to, null when it is free.
    /// The parent grid's name is never used as the projection's name.
    /// </summary>
    public static string Describe(string? name, string? parentName)
    {
        var attached = string.IsNullOrWhiteSpace(parentName) ? null : parentName;
        if (string.IsNullOrWhiteSpace(name))
            return attached is null
                ? "the projection you are aiming at"
                : $"the projection you are aiming at (attached to '{attached}')";
        return attached is null
            ? $"'{name}' (projection you are aiming at)"
            : $"'{name}' (projection you are aiming at, attached to '{attached}')";
    }
}
