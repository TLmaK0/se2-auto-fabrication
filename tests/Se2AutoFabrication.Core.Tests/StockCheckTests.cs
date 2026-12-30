using Se2AutoFabrication.Core;
using Xunit;

namespace Se2AutoFabrication.Core.Tests;

public class StockCheckTests
{
    private static readonly Dictionary<string, int> None = new();

    private static string Name(string id) => id switch
    {
        "plate" => "Steel Plate",
        "motor" => "Motor",
        "glass" => "Glass",
        _ => id,
    };

    [Fact]
    public void Missing_is_needed_minus_queued_minus_in_stock()
    {
        var needed = new Dictionary<string, int> { ["plate"] = 161, ["motor"] = 10 };
        var queued = new Dictionary<string, int> { ["plate"] = 100 };
        var stock = new Dictionary<string, int> { ["plate"] = 20, ["motor"] = 4 };

        var result = StockCheck.Missing(needed, queued, stock);

        Assert.Equal(new Dictionary<string, int> { ["plate"] = 41, ["motor"] = 6 }, result.Missing);
        Assert.Equal(new Dictionary<string, int> { ["plate"] = 120, ["motor"] = 4 }, result.Covered);
    }

    [Fact]
    public void A_second_press_finds_nothing_missing_once_everything_is_queued()
    {
        var needed = new Dictionary<string, int> { ["plate"] = 161, ["motor"] = 10 };

        var result = StockCheck.Missing(needed, needed, None);

        Assert.Empty(result.Missing);
        Assert.Equal(needed, result.Covered);
    }

    [Fact]
    public void More_than_needed_is_floored_at_zero_and_covered_is_capped_at_needed()
    {
        var needed = new Dictionary<string, int> { ["plate"] = 10 };
        var queued = new Dictionary<string, int> { ["plate"] = 8 };
        var stock = new Dictionary<string, int> { ["plate"] = 50 };

        var result = StockCheck.Missing(needed, queued, stock);

        Assert.Empty(result.Missing);
        Assert.Equal(new Dictionary<string, int> { ["plate"] = 10 }, result.Covered);
    }

    [Fact]
    public void Items_the_blueprint_does_not_need_are_ignored()
    {
        var needed = new Dictionary<string, int> { ["plate"] = 5 };
        var stock = new Dictionary<string, int> { ["glass"] = 99 };

        var result = StockCheck.Missing(needed, None, stock);

        Assert.Equal(new Dictionary<string, int> { ["plate"] = 5 }, result.Missing);
        Assert.Empty(result.Covered);
    }

    [Fact]
    public void Non_positive_amounts_are_ignored()
    {
        var needed = new Dictionary<string, int> { ["plate"] = 0, ["motor"] = 3 };
        var queued = new Dictionary<string, int> { ["motor"] = -2 };

        var result = StockCheck.Missing(needed, queued, None);

        Assert.Equal(new Dictionary<string, int> { ["motor"] = 3 }, result.Missing);
        Assert.Empty(result.Covered);
    }

    [Fact]
    public void Queued_items_are_recipe_outputs_times_remaining_runs_summed_over_entries()
    {
        var plates = new Dictionary<string, int> { ["plate"] = 10, ["slag"] = 1 };
        var motors = new Dictionary<string, int> { ["motor"] = 1 };

        var queued = StockCheck.Produced(
        [
            (plates, 3),
            (motors, 2),
            (plates, 1),
            (motors, 0),
        ]);

        Assert.Equal(new Dictionary<string, int> { ["plate"] = 40, ["slag"] = 4, ["motor"] = 2 }, queued);
    }

    [Fact]
    public void Covered_items_are_shown_as_have_over_needed_sorted_by_name()
    {
        var needed = new Dictionary<string, int> { ["plate"] = 161, ["motor"] = 10, ["glass"] = 3 };
        var check = StockCheck.Missing(
            needed, new Dictionary<string, int> { ["plate"] = 120, ["motor"] = 10 }, None);

        Assert.Equal("Motor 10/10, Steel Plate 120/161", StockCheck.FormatCovered(check, needed, Name));
    }

    [Fact]
    public void Only_the_missing_amount_is_turned_into_runs_rounded_up()
    {
        var recipes = new Dictionary<string, Recipe>
        {
            ["r-plate"] = new(new Dictionary<string, int> { ["iron"] = 1 }, new Dictionary<string, int> { ["plate"] = 10 }),
        };
        var check = StockCheck.Missing(
            new Dictionary<string, int> { ["plate"] = 161 }, new Dictionary<string, int> { ["plate"] = 120 }, None);

        var plan = RecipeExpander.TopLevel(check.Missing, recipes);

        Assert.Equal(5, Assert.Single(plan.Runs).Runs);
    }
}
