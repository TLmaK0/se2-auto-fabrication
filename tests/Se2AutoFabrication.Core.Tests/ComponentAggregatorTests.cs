using Se2AutoFabrication.Core;
using Xunit;

namespace Se2AutoFabrication.Core.Tests;

public class ComponentAggregatorTests
{
    private static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> Costs =
        new Dictionary<string, IReadOnlyDictionary<string, int>>
        {
            ["ArmorBlock"] = new Dictionary<string, int> { ["SteelPlate"] = 4 },
            ["Door"] = new Dictionary<string, int> { ["SteelPlate"] = 2, ["Motor"] = 1 },
        };

    [Fact]
    public void Sums_components_across_blocks_and_counts()
    {
        var totals = ComponentAggregator.Aggregate(
            new Dictionary<string, int> { ["ArmorBlock"] = 3, ["Door"] = 2 }, Costs);

        Assert.Equal(16, totals["SteelPlate"]);
        Assert.Equal(2, totals["Motor"]);
    }

    [Fact]
    public void Unknown_block_fails_loudly_instead_of_being_skipped()
    {
        var ex = Assert.Throws<KeyNotFoundException>(() => ComponentAggregator.Aggregate(
            new Dictionary<string, int> { ["Ghost"] = 1 }, Costs));
        Assert.Contains("Ghost", ex.Message);
    }

    [Fact]
    public void Empty_blueprint_gives_empty_totals()
    {
        Assert.Empty(ComponentAggregator.Aggregate(new Dictionary<string, int>(), Costs));
    }
}
