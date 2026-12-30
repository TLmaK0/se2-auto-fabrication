using Se2AutoFabrication.Core;
using Xunit;

namespace Se2AutoFabrication.Core.Tests;

public class ItemListTests
{
    private static readonly Dictionary<string, string> Names = new()
    {
        ["f5894a81-f036-41d8-8591-33d0ff1b021e"] = "Glass",
        ["w"] = "Wire",
    };

    private static string Name(string id) => Names.GetValueOrDefault(id, id);

    [Fact]
    public void Items_are_shown_by_display_name_with_amount_sorted_by_name()
    {
        var text = ItemList.Format(
            new Dictionary<string, int> { ["w"] = 2, ["f5894a81-f036-41d8-8591-33d0ff1b021e"] = 5 }, Name);

        Assert.Equal("Glass x5, Wire x2", text);
    }

    [Fact]
    public void A_recipe_is_described_by_the_needed_items_it_makes()
    {
        var recipe = new Recipe(
            new Dictionary<string, int> { ["sand"] = 1 },
            new Dictionary<string, int> { ["f5894a81-f036-41d8-8591-33d0ff1b021e"] = 1, ["slag"] = 1 });

        var made = ItemList.MadeBy(recipe, new Dictionary<string, int> { ["f5894a81-f036-41d8-8591-33d0ff1b021e"] = 5, ["w"] = 2 });

        Assert.Equal(new Dictionary<string, int> { ["f5894a81-f036-41d8-8591-33d0ff1b021e"] = 5 }, made);
    }

    [Fact]
    public void Nothing_to_list_gives_an_empty_text()
    {
        Assert.Equal("", ItemList.Format(new Dictionary<string, int>(), Name));
    }
}
