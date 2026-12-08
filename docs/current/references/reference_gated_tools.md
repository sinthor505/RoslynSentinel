# Reference: finding and enabling a gated tool

**Status:** CURRENT 2026-12-08. Verified against `McpServerStatus(toolListing: inactive)` and the `McpToolsetControl` schema on this date.

## Purpose
A tool you expect but cannot see is usually gated, not missing. Consult this before concluding it is
missing or building a duplicate. Moved out of CLAUDE.md "Gated tools"; the short rule stays there.

## How it works
Each launch serves a subset of the declared tools. `McpServerStatus(toolListing: inactive)` lists the rest,
with an `enabledBy` hint per tool; `toolNameFilter` narrows it.

## Usage
1. `McpServerStatus(toolListing: inactive)`, optionally with `toolNameFilter`.
2. If `enabledBy` names a `McpToolsetControl` call, make it (`names` takes tool, class or toolset names). Still
   absent from ToolSearch: ask the user for a `/mcp` reconnect.
3. If `enabledBy` names a mode or flag, report the tool and the hint to the user. This is not a blocker.
4. Empty listing: `Search(mode: "text", query: "Name = \"ToolName\"")`.

## Gotchas
- A subagent inherits no toggles: enable what its slice needs before spawning it.
