namespace Se2AutoFabrication.Core;

/// <summary>What the game's blueprint screen (F10, or the terminal's blueprints tab) shows right now.</summary>
public enum BlueprintScreenState
{
    /// <summary>The blueprint screen is not the active screen.</summary>
    NotOpen,

    /// <summary>The blueprint screen is open, but no blueprint is selected in it.</summary>
    NothingSelected,

    /// <summary>The blueprint screen is open with a blueprint selected.</summary>
    Selected,
}

/// <summary>The blueprint screen's state and, when <see cref="State"/> is Selected, the selected blueprint.</summary>
public sealed record BlueprintScreen<TBlueprint>(BlueprintScreenState State, TBlueprint? Selection)
    where TBlueprint : class;

/// <summary>Builders for <see cref="BlueprintScreen{TBlueprint}"/>.</summary>
public static class BlueprintScreen
{
    public static BlueprintScreen<T> NotOpen<T>() where T : class => new(BlueprintScreenState.NotOpen, null);

    public static BlueprintScreen<T> NothingSelected<T>() where T : class => new(BlueprintScreenState.NothingSelected, null);

    /// <summary>A null selection means nothing is selected.</summary>
    public static BlueprintScreen<T> Selected<T>(T? selection) where T : class =>
        selection is null ? NothingSelected<T>() : new(BlueprintScreenState.Selected, selection);
}

/// <summary>Where the blueprint to fabricate came from.</summary>
public enum BlueprintOrigin
{
    /// <summary>
    /// The placed, unfinished blueprint whose ghost blocks the player is aiming at (a projection).
    /// Only what it still lacks is fabricated. Aiming at a real grid never picks this.
    /// </summary>
    Aimed,

    /// <summary>The blueprint the player is holding for placement (the grid pasting tool).</summary>
    Held,

    /// <summary>
    /// The last blueprint the player held for placement this session, because none is held now:
    /// after placing a blueprint nothing is held, and this is the one most likely just placed.
    /// </summary>
    LastHeld,

    /// <summary>The blueprint the player selected in the blueprint screen.</summary>
    Selected,

    /// <summary>Nothing is aimed at, is or was held for placement, or is selected in the blueprint screen.</summary>
    None,
}

/// <summary>The blueprint to fabricate and why it was chosen. <see cref="Blueprint"/> is null only when Origin is None.</summary>
public sealed record BlueprintPick<TBlueprint>(BlueprintOrigin Origin, BlueprintScreenState Screen, TBlueprint? Blueprint)
    where TBlueprint : class
{
    /// <summary>
    /// Text for the player: the blueprint's name and why it was used, for example
    /// <c>'Rover' (selected in the blueprint screen)</c>; for Aimed, <paramref name="name"/> is already
    /// the whole label and is returned as is. When Origin is None, the whole
    /// "nothing queued" message instead.
    /// </summary>
    public string Describe(string name) => Origin switch
    {
        // The aimed projection already carries its whole label (ProjectionLabel.Describe).
        BlueprintOrigin.Aimed => name,
        BlueprintOrigin.Held => $"'{name}' (held for placement)",
        BlueprintOrigin.LastHeld => $"'{name}' (last placed)",
        BlueprintOrigin.Selected => $"'{name}' (selected in the blueprint screen)",
        _ => "Aim at a projection, or hold or place a blueprint first (or select one in the terminal); nothing queued.",
    };
}

/// <summary>Which blueprint Ctrl+F9 fabricates: aimed, else held, else last held, else selected, else none. Game-independent.</summary>
public static class BlueprintPick
{
    /// <summary>
    /// In order: the placed blueprint the player is aiming at, <paramref name="aimed"/> (null when none);
    /// the blueprint <paramref name="held"/> for placement now (null when the player holds
    /// none); the one <paramref name="lastHeld"/> for placement earlier this session (null when none
    /// was); the one selected in the blueprint screen. Otherwise nothing: there is no guess.
    /// </summary>
    public static BlueprintPick<T> Choose<T>(T? aimed, T? held, T? lastHeld, BlueprintScreen<T> screen)
        where T : class
    {
        if (aimed is not null)
            return new BlueprintPick<T>(BlueprintOrigin.Aimed, screen.State, aimed);

        if (held is not null)
            return new BlueprintPick<T>(BlueprintOrigin.Held, screen.State, held);

        if (lastHeld is not null)
            return new BlueprintPick<T>(BlueprintOrigin.LastHeld, screen.State, lastHeld);

        if (screen.State == BlueprintScreenState.Selected && screen.Selection is not null)
            return new BlueprintPick<T>(BlueprintOrigin.Selected, screen.State, screen.Selection);

        return new BlueprintPick<T>(BlueprintOrigin.None, screen.State, null);
    }
}
