using Se2AutoFabrication.Core;
using Xunit;

namespace Se2AutoFabrication.Core.Tests;

public class LastHeldTests
{
    // Sessions and blueprints are plain objects here; in game a Session and a blueprint candidate.
    private static readonly object SessionA = new();
    private static readonly object SessionB = new();

    [Fact]
    public void Nothing_is_remembered_before_anything_is_held()
    {
        var last = new LastHeld<object, string>();

        Assert.Null(last.For(SessionA));
    }

    [Fact]
    public void Remembers_the_held_blueprint_after_it_is_no_longer_held()
    {
        var last = new LastHeld<object, string>();

        last.Observe(SessionA, "Mini");
        last.Observe(SessionA, null);

        Assert.Equal("Mini", last.For(SessionA));
    }

    [Fact]
    public void The_most_recently_held_blueprint_wins()
    {
        var last = new LastHeld<object, string>();

        last.Observe(SessionA, "MiniHydroMiner");
        last.Observe(SessionA, null);
        last.Observe(SessionA, "Mini");
        last.Observe(SessionA, null);

        Assert.Equal("Mini", last.For(SessionA));
    }

    [Fact]
    public void Forgotten_when_the_session_unloads()
    {
        var last = new LastHeld<object, string>();

        last.Observe(SessionA, "Mini");
        last.Observe(null, null);

        Assert.Null(last.For(SessionA));
    }

    [Fact]
    public void Forgotten_when_the_session_changes()
    {
        var last = new LastHeld<object, string>();

        last.Observe(SessionA, "Mini");
        last.Observe(SessionB, null);

        Assert.Null(last.For(SessionB));
        Assert.Null(last.For(SessionA));
    }

    [Fact]
    public void Not_given_to_another_session_even_before_a_sample_sees_the_change()
    {
        var last = new LastHeld<object, string>();

        last.Observe(SessionA, "Mini");

        Assert.Null(last.For(SessionB));
        Assert.Null(last.For(null));
    }
}

public class SampleThrottleTests
{
    [Fact]
    public void First_sample_is_due_at_once()
    {
        var throttle = new SampleThrottle(250);

        Assert.True(throttle.Due(1_000));
    }

    [Fact]
    public void Not_due_again_before_the_interval_has_passed()
    {
        var throttle = new SampleThrottle(250);

        Assert.True(throttle.Due(1_000));
        Assert.False(throttle.Due(1_016));
        Assert.False(throttle.Due(1_249));
        Assert.True(throttle.Due(1_250));
        Assert.False(throttle.Due(1_260));
    }

    [Fact]
    public void At_most_four_samples_a_second_at_sixty_frames_a_second()
    {
        var throttle = new SampleThrottle(250);
        var due = 0;

        for (var frame = 0; frame < 60; frame++)
            if (throttle.Due(10_000 + frame * 1000 / 60)) due++;

        Assert.Equal(4, due);
    }
}
