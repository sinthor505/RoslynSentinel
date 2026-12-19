# Call-tool filter stages

Generated from `CallToolFilterNames`; do not edit. Regenerate with `scripts/Generate-ArchitectureMap.ps1`.

Outermost first. Optional stages, not listed: `NearMissRecord` (directly inside `ToolTelemetry`), `ErrorPolicy` (directly outside `WorkspaceNotLoaded`).

| # | Stage |
|---|---|
| 1 | AgentIdentity |
| 2 | ToolCallEcho |
| 3 | ToolCallTranscript |
| 4 | ResponseEmit |
| 5 | ToolTelemetry |
| 6 | TransportStamp |
| 7 | HaltStamp |
| 8 | WorkspaceStaleStamp |
| 9 | LoopLatch |
| 10 | ArgumentValidation |
| 11 | ToolError |
| 12 | WorkspaceNotLoaded |
| 13 | Drift |
| 14 | LargeResultOffload |
| 15 | WirePathRelativize |
| 16 | OrientationBreaker |
| 17 | UnrecoverableBreaker |
| 18 | ConfigurationHalt |
