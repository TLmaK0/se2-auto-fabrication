# Se2DevBridge (DEVELOPMENT ONLY)

A Space Engineers 2 plugin that lets a remote client use .NET reflection on the running game: find
types, list members (public and non-public), read and write fields and properties, call methods and
constructors, and await tasks. It exists to explore the game API while developing plugins.

**It is a development tool. Never ship it to players, never put it in a release, and never load it
outside development.** It is independent of the auto-fabrication plugin and will move to its own
repository.

Status: it compiles against game version 4.1.1.97 with 0 warnings. It has **not been run in the
game yet**. The TCP listener, the protocol handling and the reflection ops have been exercised
outside the game; the game-thread dispatch and awaiting game tasks have not.

## Security model

- It listens on **127.0.0.1 only** (TCP port 8765, or the value of the `SE2DEVBRIDGE_PORT`
  environment variable). It is not reachable from other machines.
- **There is no authentication.** Any process on the PC that can open a TCP connection to the port
  can run arbitrary code inside the game, with the rights of the user running the game. That is
  the point of the tool, and it is why it must only be loaded while you are developing.
- A web page could make a browser send an HTTP request to the port. HTTP always starts with a
  request line that is not JSON, so a connection whose first line is not a JSON object is dropped
  before anything in it runs. This is a mitigation, not authentication.
- Full reflection, including non-public members, is allowed for this dev plugin only. The
  auto-fabrication plugin keeps using the public plugin API only.

## Build

```
dotnet build devtools/Se2DevBridge -c Release -p:Game2=<folder with the game DLLs>
```

`Game2` is the `Game2` folder next to `SpaceEngineers2.exe`; it can also go in
`devtools/Se2DevBridge/Directory.Build.props.user` (git-ignored), as for the main plugin. The
project targets `net9.0` because the game runs on .NET 9. It is not in the solution and CI does not
build it, because CI has no game DLLs. The output is a single `Se2DevBridge.dll`.

## Load

The game loads plugins itself:

```
SpaceEngineers2.exe "-plugins:<full path>\Se2DevBridge.dll"
```

**Several plugins:** separate the paths with `;` inside one `-plugins:` argument:

```
SpaceEngineers2.exe "-plugins:<path>\Se2AutoFabrication.dll;<path>\Se2DevBridge.dll"
```

Checked by decompiling `Keen.VRage.Core.Plugins.PluginHost` in `VRage.Core.dll` (game 4.1.1.97):
`LoadPluginsFromArgs` takes the **first** argument that starts with `-plugins:`
(`Args.FirstOrDefault(s => s.StartsWith("-plugins:"))`), so a second `-plugins:` argument is
ignored. `LoadPlugins` then does `plugins.Split(';', StringSplitOptions.RemoveEmptyEntries)` and
loads each entry (`.dll` with `Assembly.LoadFrom`). Each assembly contributes only its first
non-abstract `IPlugin` type.

The listener starts once the engine exists and logs
`[Se2DevBridge] DEVELOPMENT ONLY remote reflection listening on 127.0.0.1:<port>, no authentication.`
in the game log.

## Protocol

UTF-8 JSON, one message per line, one client at a time (a second client waits until the first
disconnects). There is no handshake: the client sends requests straight away.

Request: `{"id":<int>,"op":"<name>", ...}`. Response: `{"id":..,"ok":true,"result":..}` or
`{"id":..,"ok":false,"error":"<type>: <message>","stack":"..."}`.

### Values in results

- `null`, strings, booleans, numbers, `Guid` (as a string) and enum values (as their name) go out
  as plain JSON. `NaN` and infinities go out as strings.
- Anything else goes out as `{"ref":<int>,"type":"<full type name>","str":"<ToString(), max 300 chars>"}`
  and the object is kept in a handle table. The same object always gets the same `ref`. Handles
  survive reconnects until `release` / `release_all`.
- An `IEnumerable` result also has `"count"` and `"items"` (the first 50 items, encoded the same way
  but without their own summary). Counting stops at 100000 (`"count_capped":true`); a failing
  enumerator adds `"enumerate_error"`.

### Arguments

- JSON primitives and `null`.
- `{"ref":n}` for a handle, `{"guid":"..."}`, `{"enum":"Full.Type.Name","value":"Name"}`, and
  `{"type":"Full.Type.Name"}` for a `System.Type`.
- Overloads are resolved by argument count (trailing optional parameters may be left out) and
  convertibility: exact type first, then numeric and string conversions (a string can also become
  an enum, `char`, `Guid` or `Type`), then `object` or an interface. Ties go to the most derived
  type; a remaining tie is an error that lists the candidates.
- For `ref`/`out` parameters pass a value or `null` (default). A method with such parameters answers
  `{"return":<value>,"byref":[<value or null, one per parameter>]}` instead of the bare value.

Type names are CLR full names, with `+` for nested types and the reflection syntax for generics,
e.g. `System.Collections.Generic.List`1[[System.String]]`. They are looked up in every loaded
assembly.

### Ops

| op | fields | result |
|---|---|---|
| `ping` | | game version string (product version of `Game2.Game.dll`) |
| `find_types` | `pattern` | up to 200 full type names containing `pattern` (case-insensitive), across all loaded assemblies |
| `members` | `type`, `pattern?` | every field, property, method, event and constructor, static and instance, public and non-public, of the type and its base types: `{kind,name,static,access,declaring_type,signature}` |
| `get` | `target`, `member`, `index?` | field or property value; `index` (a value or an array) reads an indexer such as `Item` |
| `set` | `target`, `member`, `value` | `null` |
| `invoke` | `target`, `member`, `args`, `generic?` | return value (`null` for void); `generic` is a list of type names for a generic method |
| `new` | `type`, `args` | the new object (any constructor, including non-public) |
| `await` | `ref`, `timeout_ms` | the awaited result (`null` for a task without result) |
| `release` | `refs` | number of handles released |
| `release_all` | | number of handles released |
| `log_tail` | `lines` | `{"file","lines"}`: last lines (default 50, max 5000) of the newest `*.log` in `%APPDATA%\SpaceEngineers2\Temp\Logs`, excluding the `_Stats`, `_Mission` and `_Render` logs |

`target` is `{"type":"Full.Name"}` for static members or `{"ref":n}` for an instance. Members of
base types are found too, private ones included.

### Threads and timeouts

Every op except `ping` and `log_tail` runs on the game thread, queued with
`VRageCore.UpdateQueue.Enqueue`. The listener waits 10 s by default, or `timeout_ms` (max 600000).
On timeout it answers an error and keeps serving: a request the game has not picked up yet is
skipped, and one already running finishes with its result dropped. Exceptions are caught and
returned; none reaches the game thread. A stack overflow or a hang inside a called method still
affects the game, as it would in any plugin.

### Awaiting

`await` uses the C# await pattern, as compiled code does: `GetAwaiter()`, `IsCompleted`,
`OnCompleted(Action)`, `GetResult()`. That covers `System.Threading.Tasks.Task` / `ValueTask` and the
game's own `Keen.VRage.Library.Threading.Task` / `Task<T>` (structs; their `TaskAwaiter` /
`TaskAwaiter<T>` have exactly these members, read from `VRage.Library.dll` 4.1.1.97). The awaiter is
created on the game thread, the listener waits off the game thread, `GetResult()` runs inside the
completion callback and the result is encoded back on the game thread. The game pools its tasks and
does not allow blocking waits or a second `GetResult()`, so **await a game task once**, and do not
also await it from game code.
