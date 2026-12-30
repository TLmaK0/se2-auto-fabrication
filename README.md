# se2-auto-fabrication

**Space Engineers 2 plugin that reads a blueprint and automatically queues fabrication of all its components.**

<!-- Minimum docs, created on 2026-12-30.
     This file is for whoever READS the repo from outside. AGENTS.md is for whoever WORKS in it.
     Everything below marked TO FILL IN is filled in by this project's own session, measured
     against the repo — not copied from another project. -->

## What it does

Two presses of **Ctrl+F9**: first tell it what to build (aim at a projection, or hold a blueprint),
then where to build it (aim at your base or one of its production blocks). The plugin works out
every component still missing and queues it on the assemblers and smelters of that grid and the
grids connected to it, so you do not have to add each component to each production queue by hand.
With something memorized, **Ctrl+F10** on a ship docked to your base loads that ship with the
components it needs from the base.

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

In a single-player world, Ctrl+F9 works in two steps, decided by what you are doing:

1. **Memorize what to build.** Press Ctrl+F9 while you aim at a projection's ghost blocks (a placed,
   unfinished blueprint), or hold a blueprint for placement (after "place" in the blueprint screen,
   or from a blueprint toolbar slot), or have one selected in the terminal's blueprint tab, in that
   order. Only a reference to it is remembered. The message says, for example,
   `Memorized 'Rover' (blueprint): 161 components needed. Now aim at where to build it and press Ctrl+F9.`
2. **Fabricate.** Aim at a block of your own grid (a production block is best) and press Ctrl+F9
   again. What is missing is worked out now: for a projection, what it still lacks; for a blueprint,
   its full cost. It is queued on the production blocks of that grid and the grids connected to it
   (docked by connector, for example) that are yours; the aimed production block is preferred. The
   message says, for example, `Queued 'Rover' on 'Base': ...`. A grid of someone else is never used,
   and no grid is guessed from where you stand.

The memory stays after queueing, so pressing Ctrl+F9 on the base again later adds only what is still
missing. Loading another world forgets it, and so does a memorized projection that was removed or
finished (the message says so). With nothing memorized, aiming at a grid tells you to memorize
something first; aiming at nothing tells you what to do.

Components are queued:

- on an assembler first (an assembler is any block whose recipes consume no ore);
- on a smelter or refinery only when no assembler can make that component. In SE2 the Smelter
  makes most basic components directly from ore, so many go there.

Only what is still missing is queued: components already queued on those grids or already stored
in their inventories are subtracted, so pressing Ctrl+F9 twice does not queue anything twice. The
message lists what was skipped, for example `Already have or queued: Steel Plate 120/161`.

Every message is also written to the game log, for example `Queued 'ExampleMiner' on 'Base': 161
components missing, 9 recipe(s), 8 on Smelter250, 1 on Assembler500.` The plugin uses only the
game's standard public plugin API: no Harmony, no patching. More detail in
[plugin/README.md](plugin/README.md).

### Load a ship: Ctrl+F10

With something memorized (step 1 above), aim at a ship of yours that is connected to your base by
conveyor (docked by a connector, for example) and press **Ctrl+F10**. What the memorized target
needs now (for a projection, what it still lacks; for a blueprint, its full cost), minus what the
ship already holds, is moved into the ship's own inventories (cargo containers, connectors...; not
its production blocks, and not the grids it is docked to). It comes from the inventories of your
other grids that the ship reaches through conveyors, the same rule the game's inventory screen
uses, so nothing is moved between grids that are not connected. Cargo is used before production
output inventories, and a production block's input inventory is never emptied, so no running recipe
is starved. The message says what happened, for example

`Moved to 'ExampleShip': Steel Plate 120/161, Motor 6/10. Missing in base: Motor x4. No room: Glass x3.`

A partial move is kept; pressing Ctrl+F10 again later moves only what is still missing. A ship that
is not connected, a grid that is not yours, aiming at nothing, or nothing memorized each get a
message saying what to do.

## Quality gates

From the repo root with the .NET 10 SDK: `dotnet format --verify-no-changes`,
`dotnet build -warnaserror`, `dotnet test --no-build`. The same three run in CI
(`.github/workflows/ci.yml`) on `Se2AutoFabrication.sln`, which holds the Core library and its
tests and the `devtools/Se2DevBridge.Mcp` server and its tests. The plugin and
`devtools/Se2DevBridge` need the game DLLs, so they are not in the solution and are built outside
CI.
