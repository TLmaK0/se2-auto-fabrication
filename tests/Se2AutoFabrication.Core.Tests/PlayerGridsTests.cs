using Se2AutoFabrication.Core;
using Xunit;

namespace Se2AutoFabrication.Core.Tests;

public class PlayerGridsTests
{
    // Grids are plain strings here; in game they are grid entities.
    private static readonly Dictionary<string, string[]> Links = new()
    {
        // A base with a miner docked by connector, as seen in game, and a ship of someone else docked to it.
        ["Base"] = ["Base", "Miner", "Visitor"],
        ["Miner"] = ["Miner", "Base", "Visitor"],
        ["Visitor"] = ["Visitor", "Base", "Miner"],
        ["Pod"] = ["Pod"],
        ["NpcStation"] = ["NpcStation", "DockedShip"],
        ["DockedShip"] = ["DockedShip", "NpcStation"],
    };

    private static readonly HashSet<string> Mine = ["Base", "Miner", "Pod", "DockedShip"];

    private static IEnumerable<string> Connected(string grid) => Links[grid];

    private static bool IsMine(string grid) => Mine.Contains(grid);

    [Fact]
    public void No_grid_when_the_player_aims_at_none()
    {
        var choice = PlayerGrids.ForAimed<string>(null, Connected, IsMine);

        Assert.Equal(PlayerGridStatus.NoGrid, choice.Status);
        Assert.Empty(choice.Grids);
    }

    [Fact]
    public void The_aimed_grid_comes_first_then_its_connected_owned_grids()
    {
        var choice = PlayerGrids.ForAimed("Miner", Connected, IsMine);

        Assert.Equal(PlayerGridStatus.Found, choice.Status);
        Assert.Equal(["Miner", "Base"], choice.Grids);
    }

    [Fact]
    public void A_lone_grid_is_chosen_alone()
    {
        Assert.Equal(["Pod"], PlayerGrids.ForAimed("Pod", Connected, IsMine).Grids);
    }

    [Fact]
    public void An_aimed_grid_of_someone_else_is_never_used_even_with_an_owned_grid_docked_to_it()
    {
        var choice = PlayerGrids.ForAimed("NpcStation", Connected, IsMine);

        Assert.Equal(PlayerGridStatus.NotOwned, choice.Status);
        Assert.Empty(choice.Grids);
    }
}
