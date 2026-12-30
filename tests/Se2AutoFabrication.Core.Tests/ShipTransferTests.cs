using Se2AutoFabrication.Core;
using Xunit;

namespace Se2AutoFabrication.Core.Tests;

public class ShipTransferTests
{
    // A fake world: each source holds items, each target takes at most a given amount per item, and
    // each target reaches the sources listed for it. In game they are inventories joined by conveyors.
    private sealed class World
    {
        public Dictionary<string, Dictionary<string, int>> Stock { get; } = new();
        public Dictionary<string, Dictionary<string, int>> Room { get; } = new();
        public Dictionary<string, List<string>> Reach { get; } = new();
        public Dictionary<string, Dictionary<string, int>> Received { get; } = new();
        public List<(string Source, string Target, string Item, int Asked)> Calls { get; } = [];

        public IEnumerable<string> Sources(string target, string item) =>
            Reach.GetValueOrDefault(target, []).Where(s => Stock.GetValueOrDefault(s)?.GetValueOrDefault(item) > 0);

        public int Available(string source, string item) => Stock[source].GetValueOrDefault(item);

        public int Transfer(string source, string target, string item, int amount)
        {
            Calls.Add((source, target, item, amount));
            var room = Room.GetValueOrDefault(target)?.GetValueOrDefault(item) ?? int.MaxValue;
            var moved = Math.Min(Math.Min(amount, room), Stock[source].GetValueOrDefault(item));
            Stock[source][item] -= moved;
            if (Room.TryGetValue(target, out var r)) r[item] = room - moved;
            var got = Received.TryGetValue(target, out var g) ? g : Received[target] = new();
            got[item] = got.GetValueOrDefault(item) + moved;
            return moved;
        }

        public TransferOutcome Move(IReadOnlyDictionary<string, int> wanted, params string[] targets) =>
            ShipTransfer.Move(wanted, targets, Sources, Available, Transfer);
    }

    [Fact]
    public void Wanted_is_what_is_needed_minus_what_the_ship_holds()
    {
        var wanted = ShipTransfer.Wanted(
            new Dictionary<string, int> { ["plate"] = 161, ["motor"] = 4, ["glass"] = 3 },
            new Dictionary<string, int> { ["plate"] = 41, ["glass"] = 5, ["wire"] = 9 });

        Assert.Equal(new Dictionary<string, int> { ["plate"] = 120, ["motor"] = 4 }, wanted);
    }

    [Fact]
    public void Everything_available_and_fitting_is_moved_from_several_sources()
    {
        var world = new World();
        world.Stock["cargoA"] = new() { ["plate"] = 70 };
        world.Stock["cargoB"] = new() { ["plate"] = 100 };
        world.Reach["ship"] = ["cargoA", "cargoB"];

        var outcome = world.Move(new Dictionary<string, int> { ["plate"] = 120 }, "ship");

        Assert.Equal(new Dictionary<string, int> { ["plate"] = 120 }, outcome.Moved);
        Assert.Empty(outcome.MissingInBase);
        Assert.Empty(outcome.NoRoom);
        Assert.Equal(50, world.Stock["cargoB"]["plate"]);
        Assert.Equal(120, world.Received["ship"]["plate"]);
    }

    [Fact]
    public void Sources_are_used_in_the_order_given_and_never_asked_for_more_than_still_wanted()
    {
        var world = new World();
        world.Stock["cargoA"] = new() { ["plate"] = 70 };
        world.Stock["cargoB"] = new() { ["plate"] = 100 };
        world.Reach["ship"] = ["cargoA", "cargoB"];

        world.Move(new Dictionary<string, int> { ["plate"] = 120 }, "ship");

        Assert.Equal([("cargoA", "ship", "plate", 70), ("cargoB", "ship", "plate", 50)], world.Calls);
    }

    [Fact]
    public void What_the_base_lacks_is_reported_missing()
    {
        var world = new World();
        world.Stock["cargo"] = new() { ["plate"] = 100 };
        world.Reach["ship"] = ["cargo"];

        var outcome = world.Move(new Dictionary<string, int> { ["plate"] = 120, ["motor"] = 4 }, "ship");

        Assert.Equal(new Dictionary<string, int> { ["plate"] = 100 }, outcome.Moved);
        Assert.Equal(new Dictionary<string, int> { ["plate"] = 20, ["motor"] = 4 }, outcome.MissingInBase);
        Assert.Empty(outcome.NoRoom);
    }

    [Fact]
    public void What_is_in_the_base_but_does_not_fit_is_reported_no_room()
    {
        var world = new World();
        world.Stock["cargo"] = new() { ["glass"] = 10 };
        world.Reach["ship"] = ["cargo"];
        world.Room["ship"] = new() { ["glass"] = 7 };

        var outcome = world.Move(new Dictionary<string, int> { ["glass"] = 10 }, "ship");

        Assert.Equal(new Dictionary<string, int> { ["glass"] = 7 }, outcome.Moved);
        Assert.Empty(outcome.MissingInBase);
        Assert.Equal(new Dictionary<string, int> { ["glass"] = 3 }, outcome.NoRoom);
    }

    [Fact]
    public void A_full_target_passes_on_to_the_next_target()
    {
        var world = new World();
        world.Stock["cargo"] = new() { ["glass"] = 10 };
        world.Reach["shipA"] = ["cargo"];
        world.Reach["shipB"] = ["cargo"];
        world.Room["shipA"] = new() { ["glass"] = 4 };

        var outcome = world.Move(new Dictionary<string, int> { ["glass"] = 10 }, "shipA", "shipB");

        Assert.Equal(new Dictionary<string, int> { ["glass"] = 10 }, outcome.Moved);
        Assert.Equal(4, world.Received["shipA"]["glass"]);
        Assert.Equal(6, world.Received["shipB"]["glass"]);
    }

    [Fact]
    public void Short_stock_and_no_room_are_split_between_missing_and_no_room()
    {
        var world = new World();
        world.Stock["cargo"] = new() { ["glass"] = 6 };
        world.Reach["ship"] = ["cargo"];
        world.Room["ship"] = new() { ["glass"] = 2 };

        var outcome = world.Move(new Dictionary<string, int> { ["glass"] = 10 }, "ship");

        Assert.Equal(new Dictionary<string, int> { ["glass"] = 2 }, outcome.Moved);
        Assert.Equal(new Dictionary<string, int> { ["glass"] = 4 }, outcome.MissingInBase);
        Assert.Equal(new Dictionary<string, int> { ["glass"] = 4 }, outcome.NoRoom);
    }

    [Fact]
    public void A_source_reachable_from_two_targets_is_counted_once()
    {
        var world = new World();
        world.Stock["cargo"] = new() { ["glass"] = 5 };
        world.Reach["shipA"] = ["cargo"];
        world.Reach["shipB"] = ["cargo"];
        world.Room["shipA"] = new() { ["glass"] = 0 };
        world.Room["shipB"] = new() { ["glass"] = 0 };

        var outcome = world.Move(new Dictionary<string, int> { ["glass"] = 8 }, "shipA", "shipB");

        Assert.Empty(outcome.Moved);
        Assert.Equal(new Dictionary<string, int> { ["glass"] = 3 }, outcome.MissingInBase);
        Assert.Equal(new Dictionary<string, int> { ["glass"] = 5 }, outcome.NoRoom);
    }

    [Fact]
    public void A_transfer_that_reports_more_than_asked_is_capped()
    {
        var outcome = ShipTransfer.Move<string, string>(
            new Dictionary<string, int> { ["plate"] = 5 },
            ["ship"],
            (_, _) => ["cargo"],
            (_, _) => 100,
            (_, _, _, _) => 50);

        Assert.Equal(new Dictionary<string, int> { ["plate"] = 5 }, outcome.Moved);
    }

    [Fact]
    public void Nothing_wanted_moves_nothing()
    {
        var world = new World();
        world.Stock["cargo"] = new() { ["plate"] = 5 };
        world.Reach["ship"] = ["cargo"];

        var outcome = world.Move(new Dictionary<string, int>(), "ship");

        Assert.Empty(outcome.Moved);
        Assert.Empty(world.Calls);
    }

    [Fact]
    public void The_message_lists_moved_over_wanted_then_missing_then_no_room()
    {
        var outcome = new TransferOutcome(
            new Dictionary<string, int> { ["plate"] = 161, ["motor"] = 4, ["glass"] = 3, ["wire"] = 10 },
            new Dictionary<string, int> { ["plate"] = 120, ["wire"] = 10 },
            new Dictionary<string, int> { ["plate"] = 41, ["motor"] = 4 },
            new Dictionary<string, int> { ["glass"] = 3 });
        var names = new Dictionary<string, string>
        {
            ["plate"] = "Steel Plate",
            ["motor"] = "Motor",
            ["glass"] = "Glass",
            ["wire"] = "Wire",
        };

        var message = ShipTransfer.Format("ExampleShip", outcome, id => names[id]);

        Assert.Equal(
            "Moved to 'ExampleShip': Steel Plate 120/161, Wire 10/10. Missing in base: Motor x4, Steel Plate x41. No room: Glass x3.",
            message);
    }

    [Fact]
    public void The_message_says_when_nothing_was_moved()
    {
        var outcome = new TransferOutcome(
            new Dictionary<string, int> { ["motor"] = 4 },
            new Dictionary<string, int>(),
            new Dictionary<string, int> { ["motor"] = 4 },
            new Dictionary<string, int>());

        var message = ShipTransfer.Format("ExampleShip", outcome, id => id);

        Assert.Equal("Nothing moved to 'ExampleShip'. Missing in base: motor x4.", message);
    }
}
