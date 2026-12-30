# se2-auto-fabrication

**Space Engineers 2 plugin that reads a blueprint and automatically queues fabrication of all its components.**

<!-- Minimum docs, created on 2026-12-30.
     This file is for whoever READS the repo from outside. AGENTS.md is for whoever WORKS in it.
     Everything below marked TO FILL IN is filled in by this project's own session, measured
     against the repo — not copied from another project. -->

## What it does

You save a ship or station as a blueprint, stand on (or sit in, or aim at) your own grid, and press
**Ctrl+F9**. The plugin works out every component the blueprint needs and queues them on the
assemblers and smelters of your grid and the grids connected to it, so you do not have to add each
component to each production queue by hand.

## Status

Early, but it works end to end in single player (checked in game 4.1.1.97 on Windows); one recipe
(Glass) is still refused and is being investigated. The real status is the open issues:
<https://github.com/TLmaK0/se2-auto-fabrication/issues>

## Dev tools

`devtools/Se2DevBridge.Mcp` is an MCP server that lets Claude Code drive a running game through the
Se2DevBridge dev plugin; see its [README](devtools/Se2DevBridge.Mcp/README.md). It is independent of
the plugin and will move to its own repo.

## Install and run

The game runs on .NET 9, so the plugin and `Se2AutoFabrication.Core` target `net9.0`; the tests
target `net10.0`. Build with the .NET 10 SDK (Windows or Linux), pointing the `Game2` MSBuild
property at the `Game2` folder next to `SpaceEngineers2.exe` so the build can reference the game
DLLs:

```
dotnet build plugin/Se2AutoFabrication.Plugin -c Release -p:Game2=<game>\Game2
```

Copy **both** `Se2AutoFabrication.dll` and `Se2AutoFabrication.Core.dll` from
`plugin/Se2AutoFabrication.Plugin/bin/Release/` into one folder on the game PC, for example
`%USERPROFILE%\se2-plugins\Se2AutoFabrication\`. Then set the Steam launch option (with the full
path written out):

```
-plugins:%USERPROFILE%\se2-plugins\Se2AutoFabrication\Se2AutoFabrication.dll
```

To load several plugins, put all the DLLs in **one** `-plugins:` argument separated by `;`; the game
ignores a second `-plugins:`.

In a single-player world, pick the blueprint you want to build, stand on, sit in or aim at your own
grid, and press **Ctrl+F9**. Ctrl+F9 takes, in order: the placed, unfinished blueprint you are
aiming at (its ghost blocks; aiming at a real grid never picks the projections attached to it), for
which only its unbuilt blocks are queued, on the production blocks of the grid it is attached to, or of
your own grids, or of your nearest grid within 50 m; else the blueprint you are holding for placement
(after "place" in the blueprint screen, or from a blueprint toolbar slot), else the last blueprint you
held for placement this session (so you can place it first and press Ctrl+F9 afterwards), else the
one selected in the open blueprint screen. If none applies, nothing is queued. The message says which
one it used and why. The plugin
counts the blueprint's blocks, computes the top-level components and queues them on your grid and
the grids connected to it:

- on an assembler first (an assembler is any block whose recipes consume no ore);
- on a smelter or refinery only when no assembler can make that component. In SE2 the Smelter
  makes most basic components directly from ore, so many go there.

Only what is still missing is queued: components already queued on those grids or already stored
in their inventories are subtracted, so pressing Ctrl+F9 twice does not queue anything twice. The
message lists what was skipped, for example `Already have or queued: Steel Plate 120/161`.

The game log then shows a line such as
`Queued 9 recipe(s) for MiniHydroMiner: 8 on Smelter250, 1 on Assembler500`. The plugin uses only
the game's standard public plugin API: no Harmony, no patching. More detail in
[plugin/README.md](plugin/README.md).

## Quality gates

From the repo root with the .NET 10 SDK: `dotnet format --verify-no-changes`,
`dotnet build -warnaserror`, `dotnet test --no-build`. The same three run in CI
(`.github/workflows/ci.yml`) on `Se2AutoFabrication.sln`, which holds the Core library and its
tests and the `devtools/Se2DevBridge.Mcp` server and its tests. The plugin and
`devtools/Se2DevBridge` need the game DLLs, so they are not in the solution and are built outside
CI.
