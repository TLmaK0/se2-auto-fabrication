using Se2AutoFabrication.Core;
using Xunit;

namespace Se2AutoFabrication.Core.Tests;

public class PlayerGridsTests
{
    // Grids are plain strings here; in game they are grid entities.
    private static readonly Dictionary<string, string[]> Links = new()
    {
        // A base with a miner docked by connector, as seen in game.
        ["Base"] = ["Base", "Miner"],
        ["Miner"] = ["Miner", "Base"],
        ["Pod"] = ["Pod"],
        ["NpcStation"] = ["NpcStation", "DockedShip"],
        ["DockedShip"] = ["DockedShip", "NpcStation"],
        ["NpcOutpost"] = ["NpcOutpost"],
    };

    private static readonly HashSet<string> Mine = ["Base", "Miner", "Pod", "DockedShip"];

    private static IEnumerable<string> Connected(string grid) => Links[grid];

    private static bool IsMine(string grid) => Mine.Contains(grid);

    [Fact]
    public void No_grid_when_the_player_is_on_nothing()
    {
        var choice = PlayerGrids.Choose<string>([null, null], Connected, IsMine);

        Assert.Equal(PlayerGridStatus.NoGrid, choice.Status);
        Assert.Empty(choice.Grids);
    }

    [Fact]
    public void Player_grid_and_its_connected_grids_are_chosen()
    {
        var choice = PlayerGrids.Choose(["Base"], Connected, IsMine);

        Assert.Equal(PlayerGridStatus.Found, choice.Status);
        Assert.Equal(["Base", "Miner"], choice.Grids);
    }

    [Fact]
    public void Grids_the_player_does_not_own_are_left_out()
    {
        var choice = PlayerGrids.Choose(["NpcStation"], Connected, IsMine);

        Assert.Equal(PlayerGridStatus.Found, choice.Status);
        Assert.Equal(["DockedShip"], choice.Grids);
    }

    [Fact]
    public void Not_owned_when_every_grid_the_player_is_on_belongs_to_someone_else()
    {
        var choice = PlayerGrids.Choose(["NpcOutpost"], Connected, IsMine);

        Assert.Equal(PlayerGridStatus.NotOwned, choice.Status);
        Assert.Empty(choice.Grids);
    }

    [Fact]
    public void First_anchor_with_an_owned_grid_wins()
    {
        // Standing on someone else's outpost while aiming at the own pod: the pod is used.
        var choice = PlayerGrids.Choose([null, "NpcOutpost", "Pod", "Base"], Connected, IsMine);

        Assert.Equal(PlayerGridStatus.Found, choice.Status);
        Assert.Equal(["Pod"], choice.Grids);
    }

    [Fact]
    public void Earlier_anchor_wins_over_a_later_one()
    {
        var choice = PlayerGrids.Choose(["Pod", "Base"], Connected, IsMine);

        Assert.Equal(["Pod"], choice.Grids);
    }

    [Fact]
    public void Each_grid_is_listed_once()
    {
        // Connected lists that repeat a grid, or do not list the anchor itself.
        var choice = PlayerGrids.Choose(["Base"], _ => ["Miner", "Miner"], IsMine);

        Assert.Equal(["Base", "Miner"], choice.Grids);
    }
}
