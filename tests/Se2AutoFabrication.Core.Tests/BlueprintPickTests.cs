using Se2AutoFabrication.Core;
using Xunit;

namespace Se2AutoFabrication.Core.Tests;

public class BlueprintPickTests
{
    // Blueprints are plain strings here; in game they are the game's Blueprint objects.
    private static Func<Task<string?>> Latest(string? latest, List<string> calls) => () =>
    {
        calls.Add("latest");
        return Task.FromResult(latest);
    };

    [Fact]
    public async Task Selected_blueprint_wins_and_latest_is_not_read()
    {
        var calls = new List<string>();

        var pick = await BlueprintPick.ChooseAsync(BlueprintScreen.Selected("Rover"), Latest("Miner", calls));

        Assert.Equal(BlueprintOrigin.Selected, pick.Origin);
        Assert.Equal("Rover", pick.Blueprint);
        Assert.Empty(calls);
    }

    [Fact]
    public async Task Latest_is_used_when_the_blueprint_screen_is_not_open()
    {
        var calls = new List<string>();

        var pick = await BlueprintPick.ChooseAsync(BlueprintScreen.NotOpen<string>(), Latest("Miner", calls));

        Assert.Equal(BlueprintOrigin.Latest, pick.Origin);
        Assert.Equal("Miner", pick.Blueprint);
        Assert.Equal(["latest"], calls);
    }

    [Fact]
    public async Task Latest_is_used_when_the_screen_is_open_with_nothing_selected()
    {
        var pick = await BlueprintPick.ChooseAsync(BlueprintScreen.NothingSelected<string>(), Latest("Miner", []));

        Assert.Equal(BlueprintOrigin.Latest, pick.Origin);
        Assert.Equal("Miner", pick.Blueprint);
    }

    [Fact]
    public async Task None_when_nothing_is_selected_and_there_is_no_local_blueprint()
    {
        var pick = await BlueprintPick.ChooseAsync(BlueprintScreen.NotOpen<string>(), Latest(null, []));

        Assert.Equal(BlueprintOrigin.None, pick.Origin);
        Assert.Null(pick.Blueprint);
        Assert.Equal("No blueprint selected in the blueprint screen and no local blueprint could be read; nothing queued.", pick.Describe(""));
    }

    [Fact]
    public async Task Selected_label_says_it_was_selected()
    {
        var pick = await BlueprintPick.ChooseAsync(BlueprintScreen.Selected("Rover"), Latest("Miner", []));

        Assert.Equal("'Rover' (selected in the blueprint screen)", pick.Describe("Rover"));
    }

    [Fact]
    public async Task Latest_label_says_why_when_the_screen_is_not_open()
    {
        var pick = await BlueprintPick.ChooseAsync(BlueprintScreen.NotOpen<string>(), Latest("Miner", []));

        Assert.Equal("'Miner' (most recently edited; the blueprint screen is not open)", pick.Describe("Miner"));
    }

    [Fact]
    public async Task Latest_label_says_why_when_nothing_is_selected()
    {
        var pick = await BlueprintPick.ChooseAsync(BlueprintScreen.NothingSelected<string>(), Latest("Miner", []));

        Assert.Equal("'Miner' (most recently edited; nothing is selected in the blueprint screen)", pick.Describe("Miner"));
    }
}
