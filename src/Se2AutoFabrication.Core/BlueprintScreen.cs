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
