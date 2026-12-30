# Se2AutoFabrication.Plugin (UNTESTED scaffold)

**This plugin has never been compiled or run.** The Space Engineers 2 DLLs were not available when
it was written, so every game call is a best reading of public notes, not a verified fact. It is
deliberately **not** in `Se2AutoFabrication.sln` and **not** built by CI, so the main build stays
green. Build and run it on a Windows or Linux machine with Space Engineers 2 installed.

## Build

1. Copy the first `PropertyGroup` of `Directory.Build.props` into `Directory.Build.props.user`
   (git-ignored) and set `Game2` to the folder holding the game DLLs (and `Pulsar` to deploy).
2. `dotnet build plugin/Se2AutoFabrication.Plugin`
3. Expect compile errors in `GameAdapter.cs` and `HotkeyPatch.cs`; they are the first thing to fix.

## Layout

- `Abstractions.cs`, `FabricationService.cs`: game-free. Grid, to `ComponentAggregator`, to
  `RecipeExpander`, to the assembler queue. Logic lives in `Se2AutoFabrication.Core`. These two files
  were compiled and smoke-run outside the game with fake implementations.
- `GameAdapter.cs`: the only file that calls the game. Mostly stubs that throw
  `NotImplementedException`; every game API in it is marked `// UNVERIFIED:` with its source URL.
- `HotkeyPatch.cs`: Harmony patch polling Ctrl+F9 each frame. `Plugin.cs`: entry point.

## Known open questions

- The engine already cascades sub-recipes between connected converters (see the Build Planner API
  notes). Enqueuing the full expanded plan may therefore double-queue intermediates. Test, and if so
  enqueue only the top-level items.
- Recipe and item ids, and how to reach the aimed assembler from the server session, are unknown.

## Credits

Project structure follows [CometWorks/client2-plugin-template](https://github.com/CometWorks/client2-plugin-template)
(MIT). API knowledge (`ItemConverterComponent.TryEnqueueRecipe`, `CubeBlockDefinition.Items`,
recipe walk) comes from the notes of
[viligante8/SpaceEngineers2BuildPlanner](https://github.com/viligante8/SpaceEngineers2BuildPlanner)
(MIT). No code was copied beyond short usage patterns.
