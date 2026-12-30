# se2-auto-fabrication

**Space Engineers 2 plugin that reads a blueprint and automatically queues fabrication of all its components.**

<!-- Minimum docs, created on 2026-12-30.
     This file is for whoever READS the repo from outside. AGENTS.md is for whoever WORKS in it.
     Everything below marked TO FILL IN is filled in by this project's own session, measured
     against the repo — not copied from another project. -->

## What it does

TO FILL IN: what it does, in the words of the person who has the problem. Not the architecture.

## Status

Early: only a game-independent library (component aggregation) with tests exists; there is no plugin yet. The real status is the open issues:

- Open work: `gh issue list --state open`

## Dev tools

`devtools/Se2DevBridge.Mcp` is an MCP server that lets Claude Code drive a running game through the
Se2DevBridge dev plugin; see its [README](devtools/Se2DevBridge.Mcp/README.md). It is independent of
the plugin and will move to its own repo.

## Install and run

`dotnet test` from the repo root (.NET 10 SDK). There is no plugin to install yet.

## Quality gates

`dotnet format --verify-no-changes`, `dotnet build -warnaserror`, `dotnet test --no-build` (needs the
.NET 10 SDK). Same three run in CI.
