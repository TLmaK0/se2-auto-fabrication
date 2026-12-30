using Se2AutoFabrication.Core;
using Xunit;

namespace Se2AutoFabrication.Core.Tests;

public class RecipeExpanderTests
{
    private static Recipe R(Dictionary<string, int> inputs, Dictionary<string, int> outputs, double? seconds = null) =>
        new(inputs, outputs, seconds);

    private static Dictionary<string, Recipe> Recipes(params (string Id, Recipe Recipe)[] items) =>
        items.ToDictionary(i => i.Id, i => i.Recipe);

    [Fact]
    public void Expands_multiple_levels_in_dependency_order()
    {
        var recipes = Recipes(
            ("Motor", R(new() { ["SteelPlate"] = 2, ["Wire"] = 1 }, new() { ["Motor"] = 1 }, 10)),
            ("SteelPlate", R(new() { ["Iron"] = 3 }, new() { ["SteelPlate"] = 1 }, 2)),
            ("Wire", R(new() { ["Copper"] = 1 }, new() { ["Wire"] = 1 })));

        var plan = RecipeExpander.Expand(new Dictionary<string, int> { ["Motor"] = 2 }, recipes);

        Assert.Equal(new Dictionary<string, int> { ["Iron"] = 12, ["Copper"] = 2 }, plan.RawMaterials);
        var order = plan.Runs.Select(r => r.RecipeId).ToList();
        Assert.True(order.IndexOf("SteelPlate") < order.IndexOf("Motor"));
        Assert.True(order.IndexOf("Wire") < order.IndexOf("Motor"));
        Assert.Equal(4, plan.Runs.Single(r => r.RecipeId == "SteelPlate").Runs);
        Assert.Equal(20, plan.Runs.Single(r => r.RecipeId == "Motor").TotalSeconds);
        Assert.Equal(8, plan.Runs.Single(r => r.RecipeId == "SteelPlate").TotalSeconds);
        Assert.Null(plan.Runs.Single(r => r.RecipeId == "Wire").TotalSeconds);
    }

    [Fact]
    public void Rounds_runs_up_when_output_per_run_exceeds_demand()
    {
        var recipes = Recipes(("Bolt", R(new() { ["Iron"] = 1 }, new() { ["Bolt"] = 4 })));

        var plan = RecipeExpander.Expand(new Dictionary<string, int> { ["Bolt"] = 5 }, recipes);

        Assert.Equal(2, plan.Runs.Single().Runs);
        Assert.Equal(2, plan.RawMaterials["Iron"]);
    }

    [Fact]
    public void Shared_intermediate_is_summed_once_before_rounding()
    {
        var recipes = Recipes(
            ("A", R(new() { ["Plate"] = 3 }, new() { ["A"] = 1 })),
            ("B", R(new() { ["Plate"] = 3 }, new() { ["B"] = 1 })),
            ("Plate", R(new() { ["Iron"] = 1 }, new() { ["Plate"] = 4 })));

        var plan = RecipeExpander.Expand(new Dictionary<string, int> { ["A"] = 1, ["B"] = 1 }, recipes);

        Assert.Single(plan.Runs, r => r.RecipeId == "Plate");
        Assert.Equal(2, plan.Runs.Single(r => r.RecipeId == "Plate").Runs); // 6 needed, 4 per run
        Assert.Equal(2, plan.RawMaterials["Iron"]);
    }

    [Fact]
    public void Cycle_fails_loudly_naming_an_item()
    {
        var recipes = Recipes(
            ("A", R(new() { ["B"] = 1 }, new() { ["A"] = 1 })),
            ("B", R(new() { ["A"] = 1 }, new() { ["B"] = 1 })));

        var ex = Assert.Throws<InvalidOperationException>(() =>
            RecipeExpander.Expand(new Dictionary<string, int> { ["A"] = 1 }, recipes));
        Assert.Contains("cycle", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.True(ex.Message.Contains("'A'") || ex.Message.Contains("'B'"));
    }

    [Fact]
    public void Two_recipes_producing_the_same_item_fail_loudly()
    {
        var recipes = Recipes(
            ("Plate1", R(new() { ["Iron"] = 1 }, new() { ["Plate"] = 1 })),
            ("Plate2", R(new() { ["Scrap"] = 1 }, new() { ["Plate"] = 1 })));

        var ex = Assert.Throws<InvalidOperationException>(() =>
            RecipeExpander.Expand(new Dictionary<string, int> { ["Plate"] = 1 }, recipes));
        Assert.Contains("'Plate'", ex.Message);
    }

    [Fact]
    public void Items_no_recipe_produces_are_reported_as_raw()
    {
        var plan = RecipeExpander.Expand(
            new Dictionary<string, int> { ["Ghost"] = 3 }, new Dictionary<string, Recipe>());

        Assert.Empty(plan.Runs);
        Assert.Equal(3, plan.RawMaterials["Ghost"]);
    }

    [Fact]
    public void Top_level_queues_only_recipes_for_requested_items()
    {
        var recipes = Recipes(
            ("Motor", R(new() { ["SteelPlate"] = 2 }, new() { ["Motor"] = 1 }, 10)),
            ("SteelPlate", R(new() { ["Iron"] = 3 }, new() { ["SteelPlate"] = 1 })));

        var plan = RecipeExpander.TopLevel(new Dictionary<string, int> { ["Motor"] = 2 }, recipes);

        var run = Assert.Single(plan.Runs);
        Assert.Equal("Motor", run.RecipeId);
        Assert.Equal(2, run.Runs);
        Assert.Equal(20, run.TotalSeconds);
        Assert.Empty(plan.Unproducible);
    }

    [Fact]
    public void Top_level_does_not_add_intermediate_demand_to_a_requested_item()
    {
        var recipes = Recipes(
            ("Motor", R(new() { ["SteelPlate"] = 2 }, new() { ["Motor"] = 1 })),
            ("SteelPlate", R(new() { ["Iron"] = 3 }, new() { ["SteelPlate"] = 4 })));

        var plan = RecipeExpander.TopLevel(
            new Dictionary<string, int> { ["Motor"] = 3, ["SteelPlate"] = 5 }, recipes);

        Assert.Equal(3, plan.Runs.Single(r => r.RecipeId == "Motor").Runs);
        Assert.Equal(2, plan.Runs.Single(r => r.RecipeId == "SteelPlate").Runs); // 5 requested, 4 per run
    }

    [Fact]
    public void Top_level_reports_items_no_recipe_produces()
    {
        var recipes = Recipes(("Bolt", R(new() { ["Iron"] = 1 }, new() { ["Bolt"] = 1 })));

        var plan = RecipeExpander.TopLevel(new Dictionary<string, int> { ["Ghost"] = 3, ["Bolt"] = 1 }, recipes);

        Assert.Equal(new Dictionary<string, int> { ["Ghost"] = 3 }, plan.Unproducible);
        Assert.Equal("Bolt", Assert.Single(plan.Runs).RecipeId);
    }

    [Fact]
    public void Top_level_fails_loudly_when_two_recipes_produce_a_requested_item()
    {
        var recipes = Recipes(
            ("Plate1", R(new() { ["Iron"] = 1 }, new() { ["Plate"] = 1 })),
            ("Plate2", R(new() { ["Scrap"] = 1 }, new() { ["Plate"] = 1 })),
            ("Other1", R(new() { ["Iron"] = 1 }, new() { ["Unused"] = 1 })),
            ("Other2", R(new() { ["Iron"] = 1 }, new() { ["Unused"] = 1 })));

        var ex = Assert.Throws<InvalidOperationException>(() =>
            RecipeExpander.TopLevel(new Dictionary<string, int> { ["Plate"] = 1 }, recipes));
        Assert.Contains("'Plate'", ex.Message);
        Assert.Null(Record.Exception(() =>
            RecipeExpander.TopLevel(new Dictionary<string, int> { ["Iron"] = 1 }, recipes)));
    }
}
