# Se2AutoFabrication.Plugin

The plugin **compiles against Space Engineers 2 game version 4.1.1.97** with no errors and no
warnings, and has been **run in that game version on Windows, in single player**: Ctrl+F9 queued a
blueprint's components (log: `Queued 9 recipe(s) for ExampleMiner: 8 on Smelter250, 1 on
Assembler500`), before the two-step flow below. The two-step flow (memorize, then fabricate) has
not been run in game yet. One recipe (Glass) was refused; the cause is being investigated. It needs the game DLLs to build, so it is
deliberately **not** in `Se2AutoFabrication.sln` and **not** built by CI; the main build stays green
without the game.

## Build

The game runs on .NET 9, so the plugin targets `net9.0` (a .NET 10 SDK builds it).

```
dotnet build plugin/Se2AutoFabrication.Plugin -p:Game2=<folder with the game DLLs>
```

`Game2` is the `Game2` folder next to `SpaceEngineers2.exe`. Instead of `-p:Game2=...` you can copy
the first `PropertyGroup` of `Directory.Build.props` into `Directory.Build.props.user` (git-ignored).
Without either, the default Steam location is tried. Set `DeployDir` to copy the output after each
build.

The output folder holds `Se2AutoFabrication.dll` and `Se2AutoFabrication.Core.dll`; keep the two
together. The plugin uses only the game's public API: no Harmony, no method patching, no reflection.

## Load

The game loads plugins itself, no loader needed:

```
SpaceEngineers2.exe "-plugins:<full path>\Se2AutoFabrication.dll"
```

(Or put `"-plugins:..."` in the Steam launch options.) In a single-player world, press **Ctrl+F9**
once to memorize what to build, and again, aiming at your grid, to queue it (see below). Press
**Ctrl+F10** aiming at a ship of yours docked to the base to move the memorized target's components
into it (see "Ctrl+F10: load a ship").

## What it does (MVP)

Blueprint (block counts), to component totals (`ComponentAggregator`), to the recipes that directly make those
components (`RecipeExpander.TopLevel`), to the queues of the converters that can make them. Only top-level components are
queued: an SE2 converter requests the intermediates of its queued recipes from connected
converters itself (`ItemConverterComponent.UpdateChildRequests`), so queuing them too would double
them.

- Only the grid the player aims at is searched (`PlayerGrids.ForAimed`), and only when the player
  owns it (the grid's `OwnershipComponent.Owner` equals the local player identity), plus the grids
  connected to it (`CubeGridComponent.GetAllGridsInShip`, seen in game to include connector-docked
  grids) that the player owns too. Grids are never guessed by proximity, nor from the grid the player
  stands on or sits in. Otherwise nothing is queued and the message says why. Faction-shared grids
  are not included.
- Only what is still missing is queued (`StockCheck`): the needed amount minus what the
  converters on those grids already have queued for the player (recipe outputs times the runs left,
  the recipe being crafted included; entries a converter requested from another as ingredients are
  left out) and minus what the block inventories on those grids hold (cargo containers, connectors,
  converter outputs; a converter's ingredient inventory is left out, its items are about to be
  consumed). Pressing Ctrl+F9 twice queues nothing the second time. The message lists what was
  skipped ("Already have or queued: Steel Plate 120/161"), and says so when nothing is missing.
- Each component goes to one converter on those grids that can make it
  (`ConverterChoice`). Assemblers come first; a smelter or refinery gets a component only when no
  assembler can make it. Among converters of the same kind, the one that makes the most of the
  needed components wins. Components nobody can make are named in the message.
- An assembler is a converter whose recipes consume no ore (`ItemDefinition.Type == ItemTypes.Ore`).
  In game 4.1.1.97 smelters, refineries, assemblers and fabricators all share the same component,
  definition type and recipe category, so recipe inputs are what tells them apart. Smelters make
  the basic components (steel plate, steel tube, motor, wire, construction component...) from ore,
  and no assembler can make those, so they still go to a smelter.
- When the aimed block is itself a production block, it is preferred over the others of its kind
  (`ConverterChoice.Assign(..., preferred)`); an aimed smelter still never takes a component an
  assembler can make, and a full queue still sends the component elsewhere.
- Single player only: it needs the in-process server session.
- Block cost is read from `CubeBlockDefinition.Items` (behind `IBlockCatalog`). That property is
  public and Keen's API cookbook calls it the fully computed recipe, but nobody has checked it in
  game, so it is marked UNVERIFIED.

## Two steps on one key

What Ctrl+F9 does is decided by context (`HotkeyFlow` in Core, tested without the game):

1. **Memorize** what to build, the first of:
   1. the projection whose **ghost blocks** the player aims at (`AimedProjectionReader.cs`);
   2. the blueprint **held for placement** (`HeldBlueprintReader.cs`);
   3. the blueprint **selected in the terminal blueprint tab** (`BlueprintScreenReader.cs`).

   Only a reference is kept: the projection's `ProjectionSourceComponent`, or the `Blueprint` (or a
   toolbar tile's `BlueprintId`); a held copied grid has no blueprint behind it, so its block counts
   are kept. Its cost is never stored. The message says what it needs:
   `Memorized 'Rover' (projection): 161 components needed. Now aim at where to build it and press Ctrl+F9.`
2. **Fabricate**, when none of those applies and the player aims at a **real grid** or one of its
   blocks (`AimedGridReader` in `GameAdapter.cs`: the living character's
   `InteractedEntityProviderServerComponent.InteractedEntity`, its grid through
   `CubeBlockComponent.Grid`; a projection entity is never taken for a real grid). What is missing is
   recomputed now: for a projection, the blocks still in it; for a blueprint, its full cost, loaded
   again. `FabricationService` then subtracts what is queued and in stock on the target grids and
   queues the rest: `Queued 'Rover' on 'Base': ...`.

The memory outlives a fabrication, so a second press on the base adds only what is still missing.
It is forgotten when the client session changes (another world, or back to the menu), and when a
memorized projection no longer exists (it left `GridProjectionsSessionComponent.Projections`) or is
finished (no blocks left in it); the message says so. Aiming at a real grid with nothing memorized
says to memorize something first; aiming at nothing says what to do next. There is no "last placed"
fallback: memorizing replaces it.

## Ctrl+F10: load a ship

`HotkeyFlow.PressTransfer` decides: nothing memorized, or aiming at nothing, gets a message; aiming at
a real grid with something memorized moves its components there (`GameShipTransfer.cs`, on the server
engine thread through the same update queue as fabrication). The memory is kept.

1. What the memorized target needs now is recomputed as for fabrication (`RemainingWork.Needed`).
2. Only a grid the player owns is loaded (`PlayerGrids.ForAimed`); the sources are the other grids
   connected to it that the player owns too.
3. **Targets**: the inventories of the blocks on the aimed grid only (not docked grids), except
   production blocks' input and output inventories. What the ship already holds (every inventory on
   the aimed grid but production inputs) is subtracted (`ShipTransfer.Wanted`).
4. **Sources**: for each target and item,
   `ConveyorSystemComponent.IterateReachableInventories(target, item, followEdgeDirection: false, mustContainTheItem: true)`,
   exactly as the game's `InventorySystemComponent.PullAsync` finds what to pull, kept only when on a
   source grid and allowed by every `IItemRequestModifier` on the block (`CanPullFrom`, the check
   `PullAsync` makes). A production block's **input** inventory is never a source: its items are
   about to be consumed, and taking them would starve a running recipe (the converter itself blocks
   pulling its recipe's ingredients). Cargo-like inventories come first, production **output**
   inventories after them: both hold finished goods nobody is waiting on.
5. **Move**: `InventoryComponent.TransferByDef(target, item, null, amount, allowPartial: true)`,
   which returns what moved. `ShipTransfer.Move` in Core (tested without the game) asks each source
   for no more than is still wanted, moves on to the next target when one is full, and splits what
   did not arrive into "Missing in base" (no reachable source has it) and "No room" (a source has it
   but it did not fit).

No transfer is ever made between inventories the conveyor system does not join. If none of the
ship's inventories reaches an inventory on another grid of the player's, the message says the ship
is not connected and nothing is moved.

**Not run in game yet**: every signature was read from the game assemblies' metadata (4.1.1.97) and
the behaviour from the decompiled game code.

### Reading the targets

- **Aimed projection**, on the server session: `InteractedEntity` when it carries a
  `ProjectionSourceComponent` (seen live with a welder out). Otherwise, as a fallback in case the aim
  provider does not report ghosts empty-handed (not verified), the look ray
  (`CharacterApproximateToolOriginProviderComponent.WorldTransform`, the origin the game's own raycast
  detector uses, 30 m long) is cast against each of the player's projections:
  `AggregatedWorldBoundingBox.Intersect`, then `GridProjectionAABBComponent.TryGetBlockAt` every 0.1 m
  (`ProjectionAim` in Core). The nearest ghost hit wins, unless the aimed real block is nearer.
  What it lacks is the full cost (`CubeBlockDefinition.Items`) of every block still in the projection
  (the children of its root grid builders). Half-welded blocks already on the parent grid are **not**
  counted: nothing public tells which of them came from this projection. The projection is named after
  its own root grid (`ProjectionLabel` in Core), never after the grid it is attached to; an unnamed
  one is `unnamed, attached to Base`. `ProjectionSourceComponent` has no blueprint metadata.
- **Held blueprint**: `ClientPlayersSessionComponent.TryGetActiveToolbarHandler()`, the
  `GridPastingToolbarHandlerComponent` on its entity, its `Tool`, that tool's
  `GridPastingToolComponent.ActivePrefab.PrefabOrigin`: a `Blueprint` (placed from the blueprint
  screen), a `BlueprintToolbarTile` (its `BlueprintId`, through `IBlueprints.TryLoadAsync`), or
  anything else (a copied grid, whose held bundle's blocks are counted directly).
- **Selected blueprint**: the terminal's blueprint tab (`TerminalBlueprintsScreenViewModel.SelectedBlueprint`).

A saved blueprint is then read through the game's own blueprint system (`Blueprint.TryLoadGridAsync`, with the
blueprint system component as the task lifetime, as the game itself does).
Blocks are the children of each root grid's `HierarchyComponentObjectBuilder` that carry a
`CubeBlockObjectBuilder`, keyed by their `EntityCompositeDefinition` Guid. A headless probe that
used the game's serializer counted this walk correctly on a real blueprint (81 blocks, matching its
metadata), and the in-game path has since run (see the top of this file). Anything else can feed the service through
`IBlueprintSource` (`Abstractions.cs`).

## Layout

- `Abstractions.cs`, `FabricationService.cs`: game-free. Logic lives in `Se2AutoFabrication.Core`.
- `GameBlueprints.cs`: finds the blueprint service, loads a blueprint and counts its blocks.
- `AimedProjectionReader.cs`: the projection aimed at, and what a memorized one still lacks.
- `HeldBlueprintReader.cs`, `BlueprintScreenReader.cs`: the memorizable targets (`BuildTarget`), the blueprint held for placement, and the one selected in the blueprint screen.
- `GameAdapter.cs`: the game calls (sessions, the local character, the aimed grid, block costs, item types and names, recipes, enqueue, the target grids and their converters).
- `GameShipTransfer.cs`: Ctrl+F10, the ship's and the base's inventories, conveyor reachability and the transfer.
- `Hotkey.cs`: watches Ctrl+F9 and Ctrl+F10 through the game's public `InputDeviceManager.OnBeforeProcessInput`
  event (the game's own UI subscribes to it the same way), feeds `HotkeyFlow` on the engine thread and runs its decision.
- `Plugin.cs`: `IPlugin` entry point; subscribes the hotkey once the engine exists.

Every game call is marked `// VERIFIED-SIGNATURE (game 4.1.1.97)` when its signature was read from
the game assemblies' metadata, or `// UNVERIFIED:` for a behaviour or threading assumption nobody
has checked in game. A verified signature says nothing about runtime behaviour.

## Credits

Entry point, project file and session lookup follow
[KeenSoftwareHouse/Se2PrototypeHubandSkill](https://github.com/KeenSoftwareHouse/Se2PrototypeHubandSkill)
(MIT). The client UI lookup follows
[CometWorks/client2-plugin-template](https://github.com/CometWorks/client2-plugin-template) (MIT).
API leads come from [viligante8/SpaceEngineers2BuildPlanner](https://github.com/viligante8/SpaceEngineers2BuildPlanner)
(MIT). No code was copied beyond short usage patterns.
