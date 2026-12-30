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
    /// <summary>The blueprint the player is holding for placement (the grid pasting tool).</summary>
    Held,

    /// <summary>The blueprint the player selected in the blueprint screen.</summary>
    Selected,

    /// <summary>The most recently edited local blueprint, because none was held or selected.</summary>
    Latest,

    /// <summary>Nothing was held or selected and no local blueprint could be read.</summary>
    None,
}

/// <summary>The blueprint to fabricate and why it was chosen. <see cref="Blueprint"/> is null only when Origin is None.</summary>
public sealed record BlueprintPick<TBlueprint>(BlueprintOrigin Origin, BlueprintScreenState Screen, TBlueprint? Blueprint)
    where TBlueprint : class
{
    /// <summary>
    /// Text for the player: the blueprint's name and why it was used, for example
    /// <c>'Rover' (selected in the blueprint screen)</c>. When Origin is None, the whole
    /// "nothing queued" message instead.
    /// </summary>
    public string Describe(string name) => Origin switch
    {
        BlueprintOrigin.Held => $"'{name}' (held for placement)",
        BlueprintOrigin.Selected => $"'{name}' (selected in the blueprint screen)",
        BlueprintOrigin.Latest when Screen == BlueprintScreenState.NothingSelected =>
            $"'{name}' (most recently edited; nothing is held for placement and nothing is selected in the blueprint screen)",
        BlueprintOrigin.Latest => $"'{name}' (most recently edited; nothing is held for placement and the blueprint screen is not open)",
        _ => "No blueprint held for placement or selected in the blueprint screen, and no local blueprint could be read; nothing queued.",
    };
}

/// <summary>Which blueprint Ctrl+F9 fabricates: held, else selected, else latest. Game-independent.</summary>
public static class BlueprintPick
{
    /// <summary>
    /// In order: the blueprint <paramref name="held"/> for placement (null when the player holds
    /// none); the one selected in the blueprint screen; otherwise the one <paramref name="latest"/>
    /// returns (the most recently edited local blueprint), which is only called in that case.
    /// </summary>
    public static async Task<BlueprintPick<T>> ChooseAsync<T>(T? held, BlueprintScreen<T> screen, Func<Task<T?>> latest)
        where T : class
    {
        if (held is not null)
            return new BlueprintPick<T>(BlueprintOrigin.Held, screen.State, held);

        if (screen.State == BlueprintScreenState.Selected && screen.Selection is not null)
            return new BlueprintPick<T>(BlueprintOrigin.Selected, screen.State, screen.Selection);

        var fallback = await latest();
        return new BlueprintPick<T>(fallback is null ? BlueprintOrigin.None : BlueprintOrigin.Latest, screen.State, fallback);
    }
}
