# Se2DevBridge.Mcp

An MCP server that lets Claude Code drive a running Space Engineers 2 game through the
**Se2DevBridge** dev plugin. It runs on the same Windows PC as the game. It is a development tool,
independent of the auto-fabrication plugin, and needs no game DLLs to build or test.

Each bridge op is one MCP tool: `se2_ping`, `se2_find_types`, `se2_members`, `se2_get`, `se2_set`,
`se2_invoke`, `se2_new`, `se2_await`, `se2_release` (also covers `release_all` via `all: true`) and
`se2_log_tail`. Every tool takes an optional `timeoutMs`, sent to the bridge as `timeout_ms`.
Results come back as JSON text, unchanged (for example `{"return":..,"byref":[..]}` from a method
with `ref`/`out` parameters); bridge errors come back as tool errors with the bridge's message and
stack.

## Build for the game PC

The game PC needs no .NET SDK and no ASP.NET Core runtime: publish a self-contained app (from any OS
with the .NET 10 SDK, Linux included) and copy the `publish` folder over.

```sh
dotnet publish devtools/Se2DevBridge.Mcp -c Release -r win-x64 --self-contained
# -> devtools/Se2DevBridge.Mcp/bin/Release/net10.0/win-x64/publish/  (about 110 MB, includes the runtime)
```

Copy that folder to the PC, for example to `C:\Tools\Se2DevBridge.Mcp\`. The program is
`C:\Tools\Se2DevBridge.Mcp\Se2DevBridge.Mcp.exe`.

## Run it

```text
Se2DevBridge.Mcp.exe [--transport stdio|http] [--http-port <port>]
```

| Setting | Argument | Environment variable | Default |
|---|---|---|---|
| MCP transport | `--transport stdio\|http` | `SE2DEVBRIDGE_MCP_TRANSPORT` | `stdio` |
| MCP HTTP port (always on 127.0.0.1) | `--http-port <port>` | `SE2DEVBRIDGE_MCP_PORT` | `8766` |
| Bridge host | | `SE2DEVBRIDGE_HOST` | `127.0.0.1` |
| Bridge port | | `SE2DEVBRIDGE_PORT` | `8765` |

Arguments win over environment variables.

- **stdio** (default): Claude Code starts the program itself and talks to it over stdin/stdout. Use it
  when Claude Code runs on the game PC.
- **http**: Streamable HTTP at `http://127.0.0.1:8766/mcp`. Start it yourself
  (`Se2DevBridge.Mcp.exe --transport http`) and point a Claude client at the URL. It listens on
  127.0.0.1 only, and refuses requests that name a non-local host or come from a non-local web origin,
  so a web page in a browser cannot drive the game.

The server connects to the bridge on the first tool call, not at start-up, and reconnects on the next
call after the connection drops. If the bridge cannot be reached, tools answer
`... is not reachable (game not running or Se2DevBridge not loaded): ...`; start the game with the Se2DevBridge
plugin and call again.

## Register it in Claude Code

### stdio

```sh
claude mcp add se2-devbridge -- C:\Tools\Se2DevBridge.Mcp\Se2DevBridge.Mcp.exe
```

or a project `.mcp.json` (see [`.mcp.json.example`](.mcp.json.example)):

```json
{
  "mcpServers": {
    "se2-devbridge": {
      "type": "stdio",
      "command": "C:\\Tools\\Se2DevBridge.Mcp\\Se2DevBridge.Mcp.exe",
      "args": [],
      "env": {
        "SE2DEVBRIDGE_HOST": "127.0.0.1",
        "SE2DEVBRIDGE_PORT": "8765"
      }
    }
  }
}
```

From a checkout with the .NET 10 SDK you can skip the publish and use
`"command": "dotnet", "args": ["run", "--project", "devtools/Se2DevBridge.Mcp", "--no-launch-profile"]`
(slower to start, since it builds first).

### HTTP

Start `Se2DevBridge.Mcp.exe --transport http`, then:

```sh
claude mcp add --transport http se2-devbridge http://127.0.0.1:8766/mcp
```

or in `.mcp.json`:

```json
{
  "mcpServers": {
    "se2-devbridge": { "type": "http", "url": "http://127.0.0.1:8766/mcp" }
  }
}
```

Then run `/mcp` in Claude Code to check that the server is connected, and ask it to call `se2_ping`.

## Bridge protocol (summary)

TCP to `127.0.0.1:8765`, UTF-8 JSON, one message per line, no token and no preamble: the first line
sent is already a request. Requests are `{"id":n,"op":"...",...}`; answers are
`{"id":n,"ok":true,"result":...}` or `{"id":n,"ok":false,"error":"...","stack":"..."}`, matched to
requests by id. Each call waits for its own timeout (30 s by default, or the op's `timeout_ms` plus
5 s). Game tasks are single-await: each ref can be passed to `se2_await` only once.

## Tests

`devtools/Se2DevBridge.Mcp.Tests` runs the client and both MCP transports against an in-process fake
bridge (no preamble, correlation, error pass-through, timeouts, reconnects, loopback-only HTTP). They
run with the rest of the solution: `dotnet test` from the repo root.
