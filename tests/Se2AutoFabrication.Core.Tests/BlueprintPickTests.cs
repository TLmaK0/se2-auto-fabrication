using Se2AutoFabrication.Core;
using Xunit;

namespace Se2AutoFabrication.Core.Tests;

public class BlueprintPickTests
{
    // Blueprints are plain strings here; in game they are the plugin's blueprint candidates.

    [Fact]
    public void Aimed_projection_wins_over_held_last_held_and_selected()
    {
        var pick = BlueprintPick.Choose("Ghost", "Grid", "Mini", BlueprintScreen.Selected("Rover"));

        Assert.Equal(BlueprintOrigin.Aimed, pick.Origin);
        Assert.Equal("Ghost", pick.Blueprint);
    }

    [Fact]
    public void Aimed_label_is_the_projection_label_unchanged()
    {
        // The aimed projection builds its own label (ProjectionLabel), so it is not wrapped again.
        var pick = BlueprintPick.Choose("Ghost", null, null, BlueprintScreen.NotOpen<string>());
        var label = ProjectionLabel.Describe(null, "Base");

        Assert.Equal("the projection you are aiming at (attached to 'Base')", pick.Describe(label));
    }

    [Fact]
    public void Held_blueprint_wins_over_the_last_held_and_the_selected_one()
    {
        var pick = BlueprintPick.Choose(null, "Grid", "Mini", BlueprintScreen.Selected("Rover"));

        Assert.Equal(BlueprintOrigin.Held, pick.Origin);
        Assert.Equal("Grid", pick.Blueprint);
    }

    [Fact]
    public void Held_blueprint_wins_when_the_blueprint_screen_is_not_open()
    {
        var pick = BlueprintPick.Choose(null, "Grid", null, BlueprintScreen.NotOpen<string>());

        Assert.Equal(BlueprintOrigin.Held, pick.Origin);
        Assert.Equal("Grid", pick.Blueprint);
    }

    [Fact]
    public void Held_label_says_it_is_held_for_placement()
    {
        var pick = BlueprintPick.Choose(null, "Grid", null, BlueprintScreen.NotOpen<string>());

        Assert.Equal("'Grid' (held for placement)", pick.Describe("Grid"));
    }

    [Fact]
    public void Last_held_wins_over_the_selected_one_when_nothing_is_held()
    {
        var pick = BlueprintPick.Choose(null, null, "Mini", BlueprintScreen.Selected("Rover"));

        Assert.Equal(BlueprintOrigin.LastHeld, pick.Origin);
        Assert.Equal("Mini", pick.Blueprint);
    }

    [Fact]
    public void Last_held_is_used_when_nothing_is_held_and_the_screen_is_not_open()
    {
        var pick = BlueprintPick.Choose(null, null, "Mini", BlueprintScreen.NotOpen<string>());

        Assert.Equal(BlueprintOrigin.LastHeld, pick.Origin);
        Assert.Equal("Mini", pick.Blueprint);
    }

    [Fact]
    public void Last_held_label_says_it_was_the_last_one_held_for_placement()
    {
        var pick = BlueprintPick.Choose(null, null, "Mini", BlueprintScreen.NotOpen<string>());

        Assert.Equal("'Mini' (last placed)", pick.Describe("Mini"));
    }

    [Fact]
    public void Selected_blueprint_is_used_when_nothing_is_or_was_held()
    {
        var pick = BlueprintPick.Choose(null, null, null, BlueprintScreen.Selected("Rover"));

        Assert.Equal(BlueprintOrigin.Selected, pick.Origin);
        Assert.Equal("Rover", pick.Blueprint);
    }

    [Fact]
    public void Selected_label_says_it_was_selected()
    {
        var pick = BlueprintPick.Choose(null, null, null, BlueprintScreen.Selected("Rover"));

        Assert.Equal("'Rover' (selected in the blueprint screen)", pick.Describe("Rover"));
    }

    [Theory]
    [InlineData(BlueprintScreenState.NotOpen)]
    [InlineData(BlueprintScreenState.NothingSelected)]
    public void None_when_nothing_is_held_was_held_or_is_selected(BlueprintScreenState state)
    {
        var screen = state == BlueprintScreenState.NotOpen
            ? BlueprintScreen.NotOpen<string>()
            : BlueprintScreen.NothingSelected<string>();

        var pick = BlueprintPick.Choose(null, null, null, screen);

        Assert.Equal(BlueprintOrigin.None, pick.Origin);
        Assert.Null(pick.Blueprint);
        Assert.Equal("Aim at a projection, or hold or place a blueprint first (or select one in the terminal); nothing queued.", pick.Describe(""));
    }
}
