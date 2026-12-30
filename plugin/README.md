# Se2AutoFabrication.Plugin (compiles, NOT yet run in game)

The plugin **compiles against Space Engineers 2 game version 4.1.1.97** with no errors and no
warnings. It has **never been loaded or run in the game**. It needs the game DLLs to build, so it is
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

The output folder holds `Se2AutoFabrication.dll`, `Se2AutoFabrication.Core.dll` and `0Harmony.dll`;
keep the three together.

## Load

The game loads plugins itself, no loader needed:

```
SpaceEngineers2.exe "-plugins:<full path>\Se2AutoFabrication.dll"
```

(Or put `"-plugins:..."` in the Steam launch options.) In a single-player world, press **Ctrl+F9**.

## What it does (MVP)

Blueprint (block counts), to component totals (`ComponentAggregator`), to the recipes that directly make those
components (`RecipeExpander.TopLevel`), to the assembler queue. Only top-level components are
queued: an SE2 converter requests the intermediates of its queued recipes from connected
converters itself (`ItemConverterComponent.UpdateChildRequests`), so queuing them too would double
them.

- The assembler is the converter, on any grid of the server session, whose recipes make the most
  of the needed components. Aiming at or selecting a block is not used yet.
- Single player only: it needs the in-process server session.
- Block cost is read from `CubeBlockDefinition.Items` (behind `IBlockCatalog`). That property is
  public and Keen's API cookbook calls it the fully computed recipe, but nobody has checked it in
  game, so it is marked UNVERIFIED.

## Blueprint

Ctrl+F9 reads the **most recently edited local blueprint** through the game's own blueprint
system (`IBlueprints.EnumerateAllAsync`, then `Blueprint.TryLoadGridAsync`). There is no picker yet.
Blocks are the children of each root grid's `HierarchyComponentObjectBuilder` that carry a
`CubeBlockObjectBuilder`, keyed by their `EntityCompositeDefinition` Guid. A headless probe that
used the game's serializer counted this walk correctly on a real blueprint (81 blocks, matching its
metadata). The in-game path has not been run. Anything else can feed the service through
`IBlueprintSource` (`Abstractions.cs`).

## Layout

- `Abstractions.cs`, `FabricationService.cs`: game-free. Logic lives in `Se2AutoFabrication.Core`.
- `GameBlueprints.cs`: finds the blueprint service, loads the latest blueprint, counts its blocks.
- `GameAdapter.cs`: the game calls (sessions, block costs, recipes, enqueue, assembler choice).
- `HotkeyPatch.cs`: Harmony postfix on `Session.Update` polling Ctrl+F9 on the client session.
- `Plugin.cs`: `IPlugin` entry point; patches once the engine exists.

Every game call is marked `// VERIFIED-SIGNATURE (game 4.1.1.97)` when its signature was read from
the game assemblies' metadata, or `// UNVERIFIED:` for a behaviour or threading assumption nobody
has checked in game. A verified signature says nothing about runtime behaviour.

## Credits

Entry point, project file and session lookup follow
[KeenSoftwareHouse/Se2PrototypeHubandSkill](https://github.com/KeenSoftwareHouse/Se2PrototypeHubandSkill)
(MIT). The hotkey patch follows
[CometWorks/client2-plugin-template](https://github.com/CometWorks/client2-plugin-template) (MIT).
API leads come from [viligante8/SpaceEngineers2BuildPlanner](https://github.com/viligante8/SpaceEngineers2BuildPlanner)
(MIT). No code was copied beyond short usage patterns.
