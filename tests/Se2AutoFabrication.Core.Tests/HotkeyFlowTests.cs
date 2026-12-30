using Se2AutoFabrication.Core;
using Xunit;

namespace Se2AutoFabrication.Core.Tests;

public class HotkeyFlowTests
{
    // Sessions, targets and grids are plain objects and strings here; in game they are the client
    // session, the projection or blueprint references and the aimed grids.
    private static readonly object Session = new();
    private static readonly object OtherSession = new();

    private static HotkeyFlow<object, string, string> Flow() => new(name => name);

    private static HotkeyContext<string, string> Context(
        string? projection = null, string? held = null, string? selected = null, string? grid = null) =>
        new(projection, held, selected, grid);

    [Fact]
    public void Aiming_at_a_projection_memorizes_it_before_anything_else()
    {
        var flow = Flow();

        var decision = flow.Press(Session, Context(projection: "Ghost", held: "Held", selected: "Selected", grid: "Base"));

        Assert.Equal(HotkeyStep.Memorize, decision.Step);
        Assert.Equal(new MemorizedTarget<string>(TargetKind.Projection, "Ghost"), decision.Target);
        Assert.Equal(decision.Target, flow.Memorized(Session));
    }

    [Fact]
    public void Holding_a_blueprint_memorizes_it_before_the_selected_one()
    {
        var flow = Flow();

        var decision = flow.Press(Session, Context(held: "Held", selected: "Selected", grid: "Base"));

        Assert.Equal(HotkeyStep.Memorize, decision.Step);
        Assert.Equal(new MemorizedTarget<string>(TargetKind.Blueprint, "Held"), decision.Target);
    }

    [Fact]
    public void The_blueprint_selected_in_the_terminal_is_memorized_when_nothing_is_held()
    {
        var flow = Flow();

        var decision = flow.Press(Session, Context(selected: "Selected", grid: "Base"));

        Assert.Equal(HotkeyStep.Memorize, decision.Step);
        Assert.Equal(new MemorizedTarget<string>(TargetKind.Blueprint, "Selected"), decision.Target);
    }

    [Fact]
    public void Memorizing_replaces_what_was_memorized()
    {
        var flow = Flow();
        flow.Press(Session, Context(projection: "Ghost"));

        flow.Press(Session, Context(held: "Held"));

        Assert.Equal(new MemorizedTarget<string>(TargetKind.Blueprint, "Held"), flow.Memorized(Session));
    }

    [Fact]
    public void Aiming_at_a_real_grid_fabricates_what_is_memorized_there()
    {
        var flow = Flow();
        flow.Press(Session, Context(projection: "Ghost"));

        var decision = flow.Press(Session, Context(grid: "Base"));

        Assert.Equal(HotkeyStep.Fabricate, decision.Step);
        Assert.Equal(new MemorizedTarget<string>(TargetKind.Projection, "Ghost"), decision.Target);
        Assert.Equal("Base", decision.Grid);
    }

    [Fact]
    public void The_memory_persists_after_fabricating_so_a_second_press_fabricates_again()
    {
        var flow = Flow();
        flow.Press(Session, Context(held: "Held"));
        flow.Press(Session, Context(grid: "Base"));

        var decision = flow.Press(Session, Context(grid: "Base"));

        Assert.Equal(HotkeyStep.Fabricate, decision.Step);
        Assert.Equal("Held", decision.Target?.Target);
    }

    [Fact]
    public void Aiming_at_a_real_grid_with_nothing_memorized_says_what_to_do_first()
    {
        var decision = Flow().Press(Session, Context(grid: "Base"));

        Assert.Equal(HotkeyStep.Explain, decision.Step);
        Assert.Null(decision.Target);
        Assert.Equal(
            "Nothing memorized: aim at a projection or hold a blueprint and press Ctrl+F9 first.",
            decision.Message);
    }

    [Fact]
    public void Aiming_at_nothing_with_nothing_memorized_says_how_to_start()
    {
        var decision = Flow().Press(Session, Context());

        Assert.Equal(HotkeyStep.Explain, decision.Step);
        Assert.Equal(HotkeyMessages.HowToStart, decision.Message);
    }

    [Fact]
    public void Aiming_at_nothing_with_something_memorized_says_where_to_aim()
    {
        var flow = Flow();
        flow.Press(Session, Context(projection: "Ghost"));

        var decision = flow.Press(Session, Context());

        Assert.Equal(HotkeyStep.Explain, decision.Step);
        Assert.Equal(
            "'Ghost' (projection) is memorized: aim at a grid of yours or a production block where to build it and press Ctrl+F9.",
            decision.Message);
        Assert.Equal("Ghost", flow.Memorized(Session)?.Target);
    }

    [Fact]
    public void A_session_change_forgets_what_was_memorized()
    {
        var flow = Flow();
        flow.Press(Session, Context(held: "Held"));

        var decision = flow.Press(OtherSession, Context(grid: "Base"));

        Assert.Equal(HotkeyStep.Explain, decision.Step);
        Assert.Null(flow.Memorized(OtherSession));
        Assert.Null(flow.Memorized(Session));
    }

    [Fact]
    public void No_session_forgets_what_was_memorized()
    {
        var flow = Flow();
        flow.Press(Session, Context(held: "Held"));

        flow.Observe(null);

        Assert.Null(flow.Memorized(Session));
    }

    [Fact]
    public void Forget_drops_the_target_it_names()
    {
        var flow = Flow();
        var target = flow.Press(Session, Context(projection: "Ghost")).Target!;

        flow.Forget(target);

        Assert.Null(flow.Memorized(Session));
        Assert.Equal(HotkeyStep.Explain, flow.Press(Session, Context(grid: "Base")).Step);
    }

    [Fact]
    public void Forget_keeps_a_target_memorized_after_the_one_it_names()
    {
        var flow = Flow();
        var old = flow.Press(Session, Context(projection: "Ghost")).Target!;
        flow.Press(Session, Context(held: "Held"));

        flow.Forget(old);

        Assert.Equal("Held", flow.Memorized(Session)?.Target);
    }

    [Theory]
    [InlineData(TargetKind.Projection, "projection")]
    [InlineData(TargetKind.Blueprint, "blueprint")]
    public void Memorized_message_names_the_target_its_kind_and_what_it_needs(TargetKind kind, string word)
    {
        Assert.Equal(
            $"Memorized 'Rover' ({word}): 161 components needed. Now aim at where to build it and press Ctrl+F9.",
            HotkeyMessages.Memorized("Rover", kind, 161));
    }

    [Fact]
    public void Projection_gone_message_says_it_was_forgotten()
    {
        Assert.Equal(
            "The memorized projection 'Rover' no longer exists; forgotten. " + HotkeyMessages.HowToStart,
            HotkeyMessages.ProjectionGone("Rover"));
    }

    [Fact]
    public void Projection_finished_message_says_it_was_forgotten()
    {
        Assert.Equal(
            "The memorized projection 'Rover' is finished; nothing queued, forgotten.",
            HotkeyMessages.ProjectionFinished("Rover"));
    }
    [Fact]
    public void Transfer_moves_what_is_memorized_to_the_aimed_ship()
    {
        var flow = Flow();
        var memorized = flow.Press(Session, Context(projection: "Ghost")).Target;

        var decision = flow.PressTransfer(Session, "ExampleShip");

        Assert.Equal(HotkeyStep.Transfer, decision.Step);
        Assert.Equal(memorized, decision.Target);
        Assert.Equal("ExampleShip", decision.Grid);
    }

    [Fact]
    public void Transfer_keeps_what_is_memorized_so_a_second_press_moves_only_what_is_still_missing()
    {
        var flow = Flow();
        flow.Press(Session, Context(held: "Held"));

        flow.PressTransfer(Session, "ExampleShip");
        var second = flow.PressTransfer(Session, "ExampleShip");

        Assert.Equal(HotkeyStep.Transfer, second.Step);
        Assert.Equal("Held", flow.Memorized(Session)?.Target);
    }

    [Fact]
    public void Transfer_with_nothing_memorized_explains_how_to_memorize()
    {
        var decision = Flow().PressTransfer(Session, "ExampleShip");

        Assert.Equal(HotkeyStep.Explain, decision.Step);
        Assert.Equal(HotkeyMessages.NothingMemorizedToMove, decision.Message);
    }

    [Fact]
    public void Transfer_aiming_at_nothing_asks_to_aim_at_a_ship()
    {
        var flow = Flow();
        flow.Press(Session, Context(projection: "Ghost"));

        var decision = flow.PressTransfer(Session, null);

        Assert.Equal(HotkeyStep.Explain, decision.Step);
        Assert.Equal(HotkeyMessages.AimAtShip("Ghost", TargetKind.Projection), decision.Message);
    }

    [Fact]
    public void Transfer_in_another_session_forgets_what_was_memorized()
    {
        var flow = Flow();
        flow.Press(Session, Context(projection: "Ghost"));

        var decision = flow.PressTransfer(OtherSession, "ExampleShip");

        Assert.Equal(HotkeyStep.Explain, decision.Step);
        Assert.Equal(HotkeyMessages.NothingMemorizedToMove, decision.Message);
    }

    [Fact]
    public void Transfer_without_a_session_explains_how_to_start()
    {
        var decision = Flow().PressTransfer(null, "ExampleShip");

        Assert.Equal(HotkeyMessages.HowToStart, decision.Message);
    }

    [Fact]
    public void Aim_at_ship_message_names_the_target_and_the_key()
    {
        Assert.Equal(
            "'Rover' (blueprint) is memorized: aim at a ship of yours connected to your base and press Ctrl+F10 to move its components into it.",
            HotkeyMessages.AimAtShip("Rover", TargetKind.Blueprint));
    }
}
