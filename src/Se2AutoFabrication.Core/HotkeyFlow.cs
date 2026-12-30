namespace Se2AutoFabrication.Core;

/// <summary>What a memorized target refers to.</summary>
public enum TargetKind
{
    /// <summary>A placed blueprint (a projection entity): what it still lacks is recomputed on every press.</summary>
    Projection,

    /// <summary>A saved blueprint: its full cost is fabricated.</summary>
    Blueprint,
}

/// <summary>
/// What Ctrl+F9 memorized: a reference to the projection or blueprint, never a snapshot of its cost.
/// Compared by value, so the same reference memorized twice is the same target.
/// </summary>
public sealed record MemorizedTarget<T>(TargetKind Kind, T Target)
    where T : class;

/// <summary>What one press of Ctrl+F9 does.</summary>
public enum HotkeyStep
{
    /// <summary>Step 1: remember <see cref="HotkeyDecision{T, TGrid}.Target"/> as what to build.</summary>
    Memorize,

    /// <summary>Step 2: queue what the memorized target lacks now, on <see cref="HotkeyDecision{T, TGrid}.Grid"/>.</summary>
    Fabricate,

    /// <summary>Neither: show <see cref="HotkeyDecision{T, TGrid}.Message"/>.</summary>
    Explain,
}

/// <summary>
/// What the player is doing when Ctrl+F9 is pressed, each null when not: the projection whose ghost
/// blocks they aim at, the blueprint they hold for placement, the one selected in the terminal
/// blueprint tab, and the real grid they aim at (directly or through one of its blocks).
/// </summary>
public sealed record HotkeyContext<T, TGrid>(T? AimedProjection, T? HeldBlueprint, T? SelectedBlueprint, TGrid? AimedGrid)
    where T : class
    where TGrid : class;

/// <summary>The outcome of one press. Target is set for Memorize and Fabricate, Grid for Fabricate, Message for Explain.</summary>
public sealed record HotkeyDecision<T, TGrid>(HotkeyStep Step, MemorizedTarget<T>? Target, TGrid? Grid, string? Message)
    where T : class
    where TGrid : class;

/// <summary>
/// Ctrl+F9 as two steps on one key, decided by context. Game-independent. In priority order: aiming
/// at a projection's ghost blocks, holding a blueprint for placement, or having one selected in the
/// terminal memorizes it; otherwise aiming at a real grid fabricates what is memorized there; otherwise
/// the player is told what to do. The memory outlives a fabrication, so a second press on the same
/// grid adds only what is still missing, and is forgotten when the session changes.
/// Not thread-safe: the plugin only touches it on the engine thread.
/// </summary>
/// <typeparam name="TSession">The session, compared by reference.</typeparam>
/// <typeparam name="T">A projection or blueprint reference.</typeparam>
/// <typeparam name="TGrid">A real grid.</typeparam>
public sealed class HotkeyFlow<TSession, T, TGrid>(Func<T, string> nameOf)
    where TSession : class
    where T : class
    where TGrid : class
{
    private TSession? _session;
    private MemorizedTarget<T>? _memorized;

    /// <summary>Notes the current session; another one (or none: unloaded) forgets what was memorized.</summary>
    public void Observe(TSession? session)
    {
        if (ReferenceEquals(session, _session)) return;
        _session = session;
        _memorized = null;
    }

    /// <summary>What is memorized in <paramref name="session"/>, or null.</summary>
    public MemorizedTarget<T>? Memorized(TSession? session) =>
        session is not null && ReferenceEquals(session, _session) ? _memorized : null;

    /// <summary>Forgets <paramref name="target"/>, unless something else was memorized since.</summary>
    public void Forget(MemorizedTarget<T> target)
    {
        if (Equals(_memorized, target)) _memorized = null;
    }

    /// <summary>One press of Ctrl+F9 in <paramref name="session"/>.</summary>
    public HotkeyDecision<T, TGrid> Press(TSession? session, HotkeyContext<T, TGrid> context)
    {
        Observe(session);
        if (session is null) return Explain(HotkeyMessages.HowToStart);

        var source = context.AimedProjection is { } projection ? new MemorizedTarget<T>(TargetKind.Projection, projection)
            : context.HeldBlueprint is { } held ? new MemorizedTarget<T>(TargetKind.Blueprint, held)
            : context.SelectedBlueprint is { } selected ? new MemorizedTarget<T>(TargetKind.Blueprint, selected)
            : null;
        if (source is not null)
        {
            _memorized = source;
            return new HotkeyDecision<T, TGrid>(HotkeyStep.Memorize, source, null, null);
        }

        if (context.AimedGrid is { } grid)
            return _memorized is { } target
                ? new HotkeyDecision<T, TGrid>(HotkeyStep.Fabricate, target, grid, null)
                : Explain(HotkeyMessages.NothingMemorized);

        return Explain(_memorized is { } memorized
            ? HotkeyMessages.AimWhereToBuild(nameOf(memorized.Target), memorized.Kind)
            : HotkeyMessages.HowToStart);
    }

    private static HotkeyDecision<T, TGrid> Explain(string message) => new(HotkeyStep.Explain, null, null, message);
}

/// <summary>What the player is told by <see cref="HotkeyFlow{TSession, T, TGrid}"/> and the plugin. Game-independent.</summary>
public static class HotkeyMessages
{
    public const string HowToStart =
        "Aim at a projection, hold a blueprint for placement or select one in the terminal, and press Ctrl+F9 to memorize what to build.";

    public const string NothingMemorized =
        "Nothing memorized: aim at a projection or hold a blueprint and press Ctrl+F9 first.";

    /// <summary>"projection" or "blueprint".</summary>
    public static string Word(TargetKind kind) => kind == TargetKind.Projection ? "projection" : "blueprint";

    public static string Memorized(string name, TargetKind kind, long components) =>
        $"Memorized '{name}' ({Word(kind)}): {components} components needed. Now aim at where to build it and press Ctrl+F9.";

    public static string AimWhereToBuild(string name, TargetKind kind) =>
        $"'{name}' ({Word(kind)}) is memorized: aim at a grid of yours or a production block where to build it and press Ctrl+F9.";

    public static string ProjectionGone(string name) =>
        $"The memorized projection '{name}' no longer exists; forgotten. {HowToStart}";

    public static string ProjectionFinished(string name) =>
        $"The memorized projection '{name}' is finished; nothing queued, forgotten.";
}
