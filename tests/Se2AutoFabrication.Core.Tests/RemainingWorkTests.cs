using Se2AutoFabrication.Core;
using Xunit;

namespace Se2AutoFabrication.Core.Tests;

public class RemainingWorkTests
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Costs =
        new Dictionary<string, IReadOnlyDictionary<string, int>>
        {
            ["ArmorBlock"] = new Dictionary<string, int> { ["SteelPlate"] = 4 },
            ["Door"] = new Dictionary<string, int> { ["SteelPlate"] = 2, ["Motor"] = 1 },
        };

    private static readonly IReadOnlyDictionary<string, int> NoBlocks = new Dictionary<string, int>();

    private static UnfinishedBlock Block(Dictionary<string, int> toFinish, Dictionary<string, int>? prepaid = null) =>
        new(toFinish, prepaid ?? new Dictionary<string, int>());

    [Fact]
    public void Unbuilt_blocks_need_their_full_cost()
    {
        var needed = RemainingWork.Needed(new Dictionary<string, int> { ["ArmorBlock"] = 3, ["Door"] = 1 }, Costs, []);

        Assert.Equal(new Dictionary<string, int> { ["SteelPlate"] = 14, ["Motor"] = 1 }, needed);
    }

    [Fact]
    public void A_partly_built_block_needs_what_finishes_it_minus_what_is_prepaid()
    {
        var needed = RemainingWork.Needed(NoBlocks, Costs,
            [Block(new() { ["SteelPlate"] = 5, ["Motor"] = 2 }, new() { ["SteelPlate"] = 1 })]);

        Assert.Equal(new Dictionary<string, int> { ["SteelPlate"] = 4, ["Motor"] = 2 }, needed);
    }

    [Fact]
    public void Prepaid_beyond_what_is_left_counts_as_nothing_missing_and_never_as_credit()
    {
        var needed = RemainingWork.Needed(new Dictionary<string, int> { ["ArmorBlock"] = 1 }, Costs,
            [Block(new() { ["SteelPlate"] = 2 }, new() { ["SteelPlate"] = 9 })]);

        Assert.Equal(new Dictionary<string, int> { ["SteelPlate"] = 4 }, needed);
    }

    [Fact]
    public void Prepaid_items_the_block_does_not_need_are_ignored()
    {
        var needed = RemainingWork.Needed(NoBlocks, Costs,
            [Block(new() { ["Motor"] = 1 }, new() { ["Girder"] = 3 })]);

        Assert.Equal(new Dictionary<string, int> { ["Motor"] = 1 }, needed);
    }

    [Fact]
    public void Unbuilt_and_partly_built_blocks_are_summed_per_item()
    {
        var needed = RemainingWork.Needed(new Dictionary<string, int> { ["Door"] = 2 }, Costs,
            [Block(new() { ["SteelPlate"] = 3 }), Block(new() { ["SteelPlate"] = 1, ["Motor"] = 1 })]);

        Assert.Equal(new Dictionary<string, int> { ["SteelPlate"] = 8, ["Motor"] = 3 }, needed);
    }

    [Fact]
    public void A_finished_build_needs_nothing()
    {
        var needed = RemainingWork.Needed(NoBlocks, Costs, [Block(new() { ["SteelPlate"] = 0 })]);

        Assert.Empty(needed);
    }

    [Fact]
    public void Unknown_unbuilt_block_fails_loudly_instead_of_being_skipped()
    {
        Assert.Throws<KeyNotFoundException>(() =>
            RemainingWork.Needed(new Dictionary<string, int> { ["Ghost"] = 1 }, Costs, []));
    }

    [Fact]
    public void Headline_counts_every_missing_component()
    {
        var headline = RemainingWork.Headline("'Rover' (projection you are aiming at)",
            new Dictionary<string, int> { ["SteelPlate"] = 8, ["Motor"] = 3 });

        Assert.Equal("'Rover' (projection you are aiming at): 11 components still missing", headline);
    }

    [Fact]
    public void Headline_says_when_nothing_is_missing()
    {
        var headline = RemainingWork.Headline("'Rover' (projection you are aiming at)", new Dictionary<string, int>());

        Assert.Equal("'Rover' (projection you are aiming at): nothing left to build; nothing queued.", headline);
    }
}
