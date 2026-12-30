using Keen.Game2.Client.GameSystems.PlayerControl;
using Keen.VRage.Core.Game.Components;
using Keen.Game2.Game.SessionComponents;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks;
using Keen.Game2.Simulation.WorldObjects.CubeBlocks.Production.ItemConverters;
using Keen.Game2.Simulation.WorldObjects.CubeGrids;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.Conveyors;
using Keen.Game2.Simulation.WorldObjects.CubeGrids.ResourceDistribution.PersistentRequests;
using Keen.Game2.Simulation.WorldObjects.Items;
using Keen.VRage.Core.Game.Systems;
using Keen.VRage.Library.Diagnostics;
using Keen.VRage.Library.Mathematics;
using Se2AutoFabrication.Core;

namespace Se2AutoFabrication.Plugin;

/// <summary>
/// Ctrl+F10: moves what the memorized target needs now, minus what the aimed ship already holds, from
/// the inventories the ship reaches by conveyor into the ship's own inventories. The plan is Core's
/// <see cref="ShipTransfer"/>; this class only supplies the game's reachability and transfer.
///
/// Rules, each the game's own or stricter:
/// - Reachability is the game's: sources come only from ConveyorSystemComponent.IterateReachableInventories
///   started at a ship inventory, with the item as filter, exactly as InventorySystemComponent.PullAsync
///   does, so sorters, filters and an undocked connector are respected. Nothing is moved between
///   inventories the conveyor system does not join.
/// - Targets: the inventories of the blocks on the aimed grid only (not the grids it is docked to),
///   except production blocks' input and output inventories, which are not storage.
/// - Sources: inventories on the other grids joined to the ship that the player owns. A production
///   block's input inventory is never a source: what is there is about to be consumed by its queue, so
///   taking it would starve a running recipe (the game itself blocks pulling a recipe's ingredients, see
///   ItemConverterComponent.CanPullFrom, and that check is applied too). Cargo-like inventories (cargo
///   containers, connectors...) are used first, production output inventories after them, both being
///   finished goods nobody is waiting on.
/// Engine thread only, on the server session.
/// </summary>
internal static class GameShipTransfer
{
    /// <summary>Moves what is wanted and returns the message for the player.</summary>
    /// <param name="client">The client session (local player identity).</param>
    /// <param name="server">The server session, whose inventories are changed.</param>
    /// <param name="ship">The grid the player aims at.</param>
    /// <param name="targetName">The memorized projection's or blueprint's name.</param>
    /// <param name="needed">Item id to amount the memorized target needs now.</param>
    public static string Run(
        Session client, Session server, CubeGridComponent ship, string targetName, IReadOnlyDictionary<string, int> needed)
    {
        var shipName = GameConverterLocator.Name(ship);

        // VERIFIED-SIGNATURE (game 4.1.1.97): Session.Scene, Scene.IsCurrentThreadDCS().
        // UNVERIFIED: the engine update queue is a DCS-synchronised thread (as for fabrication).
        if (!server.Scene.IsCurrentThreadDCS()) return $"Nothing moved to '{shipName}': not on the game thread.";

        var me = client.TryGet<ClientPlayersSessionComponent>()?.LocalPlayerIdentity;
        if (me is null) return $"Nothing moved to '{shipName}': local player not found.";
        var choice = PlayerGrids.ForAimed(ship, GameConverterLocator.Connected, g => GameConverterLocator.IsOwnedBy(g.Entity, me.Value));
        if (choice.Status != PlayerGridStatus.Found) return HotkeyMessages.NotYours(shipName);
        var sourceGrids = choice.Grids.Where(g => !ReferenceEquals(g, ship)).ToHashSet();

        // VERIFIED-SIGNATURE (game 4.1.1.97): ItemConverterComponent.InputInventory / OutputInventory
        //   (public readonly fields, InventoryComponent).
        var inputs = new HashSet<InventoryComponent>();
        var outputs = new HashSet<InventoryComponent>();
        foreach (var grid in choice.Grids)
            grid.VisitAllBlocksWithComponent<ItemConverterComponent>(c =>
            {
                inputs.Add(c.InputInventory);
                outputs.Add(c.OutputInventory);
            }, false);

        var shipInventories = Inventories(ship);
        var inShip = Count(shipInventories.Where(i => !inputs.Contains(i)));
        // VERIFIED-SIGNATURE (game 4.1.1.97): InventoryComponent.ConveyorSystem (ConveyorSystemComponent?).
        var targets = shipInventories
            .Where(i => !inputs.Contains(i) && !outputs.Contains(i) && i.ConveyorSystem is not null)
            .ToList();
        if (targets.Count == 0) return HotkeyMessages.NoInventory(shipName);
        if (!targets.Any(t => Reachable(t, null, false).Any(i => IsOn(i, sourceGrids))))
            return HotkeyMessages.NotConnected(shipName);

        var wanted = ShipTransfer.Wanted(needed, inShip);
        if (wanted.Count == 0) return HotkeyMessages.AlreadyLoaded(shipName, targetName);

        var definitions = new Dictionary<string, ItemDefinition?>();
        ItemDefinition? Def(string id) =>
            definitions.TryGetValue(id, out var d) ? d : definitions[id] = GameItemCatalog.Find(id);

        IEnumerable<InventoryComponent> Sources(InventoryComponent target, string id)
        {
            if (Def(id) is not { } item || !Allows(target, m => m.CanPushTo(target, item))) return [];
            return Reachable(target, item, true)
                .Where(i => IsOn(i, sourceGrids) && !inputs.Contains(i) && Allows(i, m => m.CanPullFrom(i, item)))
                .OrderBy(i => outputs.Contains(i) ? 1 : 0) // stable: cargo first, then production outputs
                .ToList();
        }

        // VERIFIED-SIGNATURE (game 4.1.1.97): FixedPoint InventoryComponent.CountItem(ItemDefinition).
        int Available(InventoryComponent source, string id) =>
            Def(id) is { } item ? FixedPoint.Floor(source.CountItem(item)).ToIntSafe() : 0;

        // VERIFIED-SIGNATURE (game 4.1.1.97): FixedPoint InventoryComponent.TransferByDef(InventoryComponent to,
        //   ItemDefinition itemDef, int? itemIdxTarget, FixedPoint? amount, bool allowPartial).
        // Read from the game assemblies (4.1.1.97): returns the amount moved, 0 when the item does not fit
        //   the target's filter or there is no room; with allowPartial it moves what fits.
        //   InventorySystemComponent.PullAsync calls it exactly so, on each reachable source in turn.
        // UNVERIFIED: run in game, and that a transfer made from the engine update queue replicates to the
        //   client like one made by the game's own pull.
        int Transfer(InventoryComponent source, InventoryComponent target, string id, int amount)
        {
            if (Def(id) is not { } item) return 0;
            try
            {
                return FixedPoint.Floor(source.TransferByDef(target, item, null, amount, allowPartial: true)).ToIntSafe();
            }
            catch (Exception e)
            {
                Log.Default.WriteLine(LogSeverity.Error, $"[{Plugin.Name}] transfer failed: {e}");
                return 0;
            }
        }

        var outcome = ShipTransfer.Move<InventoryComponent, InventoryComponent>(wanted, targets, Sources, Available, Transfer);
        return ShipTransfer.Format(shipName, outcome, new GameItemCatalog().DisplayName);
    }

    /// <summary>Every inventory of every block on the grid (a block may have several, e.g. a converter's input and output).</summary>
    // VERIFIED-SIGNATURE (game 4.1.1.97): as in GameConverterLocator.InStock.
    private static List<InventoryComponent> Inventories(CubeGridComponent grid)
    {
        var result = new List<InventoryComponent>();
        grid.VisitAllBlocksWithComponent<CubeBlockComponent>(
            block => result.AddRange(block.Entity.Components.OfType<InventoryComponent>()), false);
        return result;
    }

    /// <summary>Item id to whole amount held in the inventories.</summary>
    private static Dictionary<string, int> Count(IEnumerable<InventoryComponent> inventories)
    {
        var count = new Dictionary<string, int>();
        foreach (var inventory in inventories)
            foreach (var stack in inventory.Items)
            {
                if (stack.Definition is null) continue;
                var key = GameBlockCatalog.ItemId(stack.Definition);
                count[key] = count.GetValueOrDefault(key) + FixedPoint.Floor(stack.Amount).ToIntSafe();
            }
        return count;
    }

    /// <summary>The inventories the conveyor system joins to <paramref name="start"/>, as the game's PullAsync finds them.</summary>
    // VERIFIED-SIGNATURE (game 4.1.1.97): static ConveyorSystemComponent.ReachableInventoriesEnumerator
    //   ConveyorSystemComponent.IterateReachableInventories(InventoryComponent invStart, ItemDefinition? filterItem,
    //   bool followEdgeDirection = true, bool mustContainTheItem = false); the enumerator is a disposable
    //   struct with GetEnumerator(), MoveNext() and Current (InventoryComponent).
    // Read from the game assemblies (4.1.1.97): it walks the conveyor graph from the start inventory's node
    //   (across connector links), skips the start inventory, and with a filter item keeps only
    //   inventories the item fits; with mustContainTheItem only those holding it. PullAsync passes
    //   followEdgeDirection false and mustContainTheItem true. It is collected into a list before any
    //   transfer, and disposed (foreach) because it rents pooled buffers.
    // UNVERIFIED: run in game; that a ship docked by a connector reaches the base's cargo through it.
    private static List<InventoryComponent> Reachable(InventoryComponent start, ItemDefinition? item, bool mustContain)
    {
        var result = new List<InventoryComponent>();
        if (start.ConveyorSystem is null) return result;
        foreach (var inventory in ConveyorSystemComponent.IterateReachableInventories(start, item, false, mustContain))
            if (inventory is not null) result.Add(inventory);
        return result;
    }

    /// <summary>True when the inventory belongs to a block on one of the grids.</summary>
    // VERIFIED-SIGNATURE (game 4.1.1.97): Component.Entity, CubeBlockComponent.Grid (CubeGridComponent).
    // Seen in game 4.1.1.97 through the dev bridge: cargo, connector and converter inventories are on the
    //   block entity, which has the CubeBlockComponent.
    private static bool IsOn(InventoryComponent inventory, HashSet<CubeGridComponent> grids) =>
        inventory.Entity?.TryGet<CubeBlockComponent>()?.Grid is { } grid && grids.Contains(grid);

    /// <summary>Every IItemRequestModifier on the inventory's block allows it, as InventorySystemComponent's private CanPullFrom/CanPushTo check.</summary>
    // VERIFIED-SIGNATURE (game 4.1.1.97): public interface IItemRequestModifier { bool CanPullFrom(InventoryComponent,
    //   ItemDefinition); bool CanPushTo(InventoryComponent, ItemDefinition); }, implemented by
    //   InventoryComponent (PreventStockpilingFromRemovingItems / ...AddingItems) and ItemConverterComponent
    //   (blocks pulling its recipe's ingredients out of its input inventory).
    private static bool Allows(InventoryComponent inventory, Func<IItemRequestModifier, bool> check) =>
        inventory.Entity is not { } entity || entity.Components.OfType<IItemRequestModifier>().All(check);
}
