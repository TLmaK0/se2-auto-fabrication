using Se2AutoFabrication.Core;
using Xunit;

namespace Se2AutoFabrication.Core.Tests;

public class BlockNamesTests
{
    [Fact]
    public void Names_that_are_already_unique_are_kept_as_they_are()
    {
        Assert.Equal(["Smelter", "Assembler"], BlockNames.Distinct(["Smelter", "Assembler"]));
    }

    [Fact]
    public void Blocks_that_share_a_name_are_numbered_in_order()
    {
        Assert.Equal(
            ["Smelter (1)", "Assembler", "Smelter (2)"],
            BlockNames.Distinct(["Smelter", "Assembler", "Smelter"]));
    }

    [Fact]
    public void A_number_never_repeats_a_name_a_block_already_has()
    {
        Assert.Equal(
            ["Smelter (2)", "Smelter (1)", "Smelter (3)"],
            BlockNames.Distinct(["Smelter (2)", "Smelter", "Smelter"]));
    }

    [Fact]
    public void An_empty_list_has_no_names()
    {
        Assert.Empty(BlockNames.Distinct([]));
    }
}
