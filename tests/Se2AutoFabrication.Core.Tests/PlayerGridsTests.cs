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

public class NearestPlayerGridsTests
{
    private static readonly Dictionary<string, string[]> Links = new()
    {
        ["Base"] = ["Base", "Miner"],
        ["Miner"] = ["Miner", "Base"],
        ["Pod"] = ["Pod"],
        ["NpcOutpost"] = ["NpcOutpost"],
        ["Rock"] = ["Rock"],
    };

    private static readonly HashSet<string> Mine = ["Base", "Miner", "Pod", "Rock"];
    private static readonly HashSet<string> WithProduction = ["Base", "Pod"];

    private static PlayerGridChoice<string> Nearest(params (string, double)[] grids) =>
        PlayerGrids.Nearest(grids, 50, g => Links[g], Mine.Contains, WithProduction.Contains);

    [Fact]
    public void Nearest_owned_grid_with_production_and_its_connected_grids_are_chosen()
    {
        var choice = Nearest(("Pod", 30), ("Miner", 12));

        Assert.Equal(PlayerGridStatus.Found, choice.Status);
        Assert.Equal(["Miner", "Base"], choice.Grids);
    }

    [Fact]
    public void Grids_of_others_are_skipped_however_near()
    {
        var choice = Nearest(("NpcOutpost", 1), ("Pod", 40));

        Assert.Equal(["Pod"], choice.Grids);
    }

    [Fact]
    public void A_grid_with_no_production_on_it_or_its_connected_grids_is_skipped()
    {
        var choice = Nearest(("Rock", 2), ("Pod", 40));

        Assert.Equal(["Pod"], choice.Grids);
    }

    [Fact]
    public void Grids_beyond_the_limit_are_never_chosen()
    {
        var choice = Nearest(("Pod", 50.5));

        Assert.Equal(PlayerGridStatus.NoGrid, choice.Status);
        Assert.Empty(choice.Grids);
    }
}

public class ProjectionPlayerGridsTests
{
    private static readonly Dictionary<string, string[]> Links = new()
    {
        ["Base"] = ["Base", "Miner"],
        ["Miner"] = ["Miner", "Base"],
        ["Pod"] = ["Pod"],
        ["NewBuild"] = ["NewBuild"],
        ["NpcOutpost"] = ["NpcOutpost"],
    };

    private static readonly HashSet<string> Mine = ["Base", "Miner", "Pod", "NewBuild"];
    private static readonly HashSet<string> WithProduction = ["Base", "Pod"];

    private static PlayerGridChoice<string> For(string? parent, string?[] anchors, params (string, double)[] nearby) =>
        PlayerGrids.ForProjection(parent, anchors, nearby, 50, g => Links[g], Mine.Contains, WithProduction.Contains);

    [Fact]
    public void The_parent_grid_and_its_connected_grids_come_first()
    {
        var choice = For("Miner", ["Pod"], ("Pod", 1));

        Assert.Equal(["Miner", "Base"], choice.Grids);
    }

    [Fact]
    public void A_parent_with_no_production_falls_back_to_the_grid_the_player_is_on()
    {
        // A fresh build attached to a lone grid: the welding happens there, the assembler is elsewhere.
        var choice = For("NewBuild", ["Pod"]);

        Assert.Equal(["Pod"], choice.Grids);
    }

    [Fact]
    public void A_parent_of_someone_else_is_not_used()
    {
        var choice = For("NpcOutpost", ["Pod"]);

        Assert.Equal(["Pod"], choice.Grids);
    }

    [Fact]
    public void On_no_grid_the_nearest_owned_grid_with_production_is_used()
    {
        var choice = For("NewBuild", [null, null], ("NewBuild", 0), ("Base", 20), ("Pod", 45));

        Assert.Equal(PlayerGridStatus.Found, choice.Status);
        Assert.Equal(["Base", "Miner"], choice.Grids);
    }

    [Fact]
    public void A_grid_the_player_is_on_without_production_is_reported_when_nothing_else_has_any()
    {
        var choice = For(null, ["NewBuild"], ("NewBuild", 0));

        Assert.Equal(PlayerGridStatus.Found, choice.Status);
        Assert.Equal(["NewBuild"], choice.Grids);
    }

    [Fact]
    public void Nothing_when_no_owned_grid_with_production_is_near()
    {
        var choice = For(null, [null], ("Base", 80));

        Assert.Equal(PlayerGridStatus.NoGrid, choice.Status);
    }
}
