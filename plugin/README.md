# Se2AutoFabrication.Plugin

The plugin **compiles against Space Engineers 2 game version 4.1.1.97** with no errors and no
warnings, and has been **run in that game version on Windows, in single player**: Ctrl+F9 queued a
blueprint's components (log: `Queued 9 recipe(s) for MiniHydroMiner: 8 on Smelter250, 1 on
Assembler500`). One recipe (Glass) was refused; the cause is being investigated. It needs the game DLLs to build, so it is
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

(Or put `"-plugins:..."` in the Steam launch options.) In a single-player world, press **Ctrl+F9**.

## What it does (MVP)

Blueprint (block counts), to component totals (`ComponentAggregator`), to the recipes that directly make those
components (`RecipeExpander.TopLevel`), to the queues of the converters that can make them. Only top-level components are
queued: an SE2 converter requests the intermediates of its queued recipes from connected
converters itself (`ItemConverterComponent.UpdateChildRequests`), so queuing them too would double
them.

- Only the player's grid is searched (`PlayerGrids`): the grid the player sits in, stands on or
  aims at (in that order), plus the grids connected to it (`CubeGridComponent.GetAllGridsInShip`,
  seen in game to include connector-docked grids), keeping only the grids the player owns (the
  grid's `OwnershipComponent.Owner` equals the local player identity). With no such grid nothing is
  queued and the message says why. Faction-shared grids are not included.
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
- Choosing one particular block (the aimed-at block alone) is not done yet.
- Single player only: it needs the in-process server session.
- Block cost is read from `CubeBlockDefinition.Items` (behind `IBlockCatalog`). That property is
  public and Keen's API cookbook calls it the fully computed recipe, but nobody has checked it in
  game, so it is marked UNVERIFIED.

## Blueprint

Ctrl+F9 picks the blueprint in this order (`BlueprintPick` in Core), and the message says which:

1. The placed, unfinished blueprint whose **ghost blocks** the player is aiming at
   (`AimedProjectionReader.cs`), on the server session. Empty-handed, the aim providers do not report
   ghost blocks (seen live: `InteractedEntity` null, and `CurrentInteraction.ProjectionTargetBlock`
   names no projection), so the look ray (`CharacterApproximateToolOriginProviderComponent.WorldTransform`,
   the origin the game's own raycast detector uses, 30 m long) is cast against each of the player's
   projections: `AggregatedWorldBoundingBox.Intersect`, then `GridProjectionAABBComponent.TryGetBlockAt`
   every 0.1 m (`ProjectionAim` in Core). The nearest ghost hit wins, unless the aimed real block is
   nearer. With a welder out, an `InteractedEntity` carrying a `ProjectionSourceComponent` is used
   directly. Aiming at a real grid never picks a projection, even with projections attached to it.
   Only the unbuilt blocks are fabricated: the full cost (`CubeBlockDefinition.Items`) of every block
   still in the projection (the children of its root grid builders). Half-welded blocks already on the
   parent grid are **not** counted: nothing public tells which of them came from this projection. The
   projection is named after its own root grid (`ProjectionLabel` in Core), never after the grid it is
   attached to: `'Rover' (projection you are aiming at, attached to 'Base')`, or `the projection you
   are aiming at (attached to 'Base')` without a name; `ProjectionSourceComponent` has no blueprint
   metadata. Production blocks come from the first group with one of (`PlayerGrids.ForProjection`):
   the grid the projection is attached to and its connected grids; the player's grids as below; the
   nearest owned grid within 50 m of the player or the aimed point.
2. The one **held for placement** in the grid pasting tool (`HeldBlueprintReader.cs`):
   `ClientPlayersSessionComponent.TryGetActiveToolbarHandler()`, the `GridPastingToolbarHandlerComponent`
   on its entity, its `Tool`, that tool's `GridPastingToolComponent.ActivePrefab.PrefabOrigin`. A
   `Blueprint` origin (placed from the blueprint screen) or a `BlueprintToolbarTile` origin (its
   `BlueprintId`, through `IBlueprints.TryLoadAsync`) is loaded like any other blueprint; a copied grid
   has no blueprint behind it, so the held bundle's blocks are counted directly.
3. The **last one held for placement this session** (`LastHeld` in Core): after a blueprint is placed
   the tool holds nothing, so this is the one just placed. `Hotkey.cs` samples the tool at most four
   times a second (`SampleThrottle`) from the same `InputDeviceManager.OnBeforeProcessInput` event,
   on the engine update queue, and keeps only the `Blueprint` or the tile's `BlueprintId`, never the
   bundle. A held copied grid is not remembered. A sample from another client session, or with none
   (world unloaded), forgets it.
4. The one **selected in the open blueprint screen** (`BlueprintScreenReader.cs`).

Otherwise nothing is queued, and the message asks to aim at a projection, or hold or place a blueprint first.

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
- `AimedProjectionReader.cs`: the placed blueprint aimed at and what it still lacks.
- `HeldBlueprintReader.cs`, `BlueprintScreenReader.cs`: the blueprint held for placement, and the one selected in the blueprint screen.
- `GameAdapter.cs`: the game calls (sessions, block costs, item types and names, recipes, enqueue, the player's grids and their converters).
- `Hotkey.cs`: watches Ctrl+F9 through the game's public `InputDeviceManager.OnBeforeProcessInput`
  event (the game's own UI subscribes to it the same way) and queues the work on the engine thread.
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
