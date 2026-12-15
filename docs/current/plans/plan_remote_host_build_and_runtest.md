# Plan: optional `host` parameter on Build and RunTest that runs on a remote SSH host

**Status:** STAGE 1 IMPLEMENTED 2026-12-15 (scripts only, no server code); later stages are draft ideas, not designed. Stage 1 = `scripts/Sync-RemoteHost.ps1` + `scripts/remote-hosts.json` + a second MCP server on the host over `ssh` stdio. Not closed: stages 2 and 3 below remain.

## Stage 1 as built (owner approved "proceed with stage 1", 2026-12-15)

- `pwsh scripts\Sync-RemoteHost.ps1 [-HostAlias x] [-Deploy] [-ServerBuild dir] [-ShowMcpEntry]`; hosts in `scripts/remote-hosts.json`
  (alias, ssh target, remoteRoot, solution, tool list, default). The remote tree `<remoteRoot>\tree` is a one-way mirror, never edited.
- Sync = snapshot commit via a temporary index (committed + uncommitted + untracked, not ignored; unchanged tree reuses the last
  snapshot), incremental git bundle, scp, remote fetch and `checkout --force --detach`. Measured: first sync + deploy 19 s (38.5 MB),
  later syncs 6-8 s and ~6 KB.
- `-Deploy` copies the newest local `builds\*\Advanced` to `<remoteRoot>\server\<name>`, writes `current.txt` and `start-server.cmd`
  (stdio server restricted to the host's `tools`, `--solution` on the mirror, auto-loads).
- Verified through `ssh -T <host> start-server.cmd` with a stdio MCP probe: `Build` (project RoslynSentinel.Common, cold) Succeeded in
  69 s; `RunTest` (RoslynSentinel.Tests.Resolution, fast) 155/155 passed in 55 s; the server exits 0 when stdin closes. Results carry
  remote-relative paths (`.roslynsentinel/testruns/...`) and `isServerBinaryStale: true`: explained by `McpServerStatus.binaryStaleness`
  (commits in the mirrored tree touching server source since the deployed `buildSha`); expected noise, redeploy with `-Deploy` to clear it.
- Verified from Claude itself (2026-12-15, after `.mcp.json` entry + session restart): `mcp__remote_sinthor2__RunTest` on
  RoslynSentinel.Tests.Resolution 155/155 passed in 86 s (warm server, fresh sync), `McpServerStatus` solution Loaded, 42 projects.
  Claude Code accepts `ssh` as a stdio MCP command.
- Use: register `pwsh scripts\Sync-RemoteHost.ps1 -ShowMcpEntry` output in `.mcp.json` (owner action, restart the session), sync
  before each remote run, then call the remote server's `Build`/`RunTest` (tool prefix `remote_<alias>`). Hooks matching `.*__RunTest`
  apply to those tools (Q5). The probe scripts are in the scratch root `plan_design_remote_host\`.
- Later stages (ideas): 2 = a `RemoteSync` tool on the local server doing the same steps (or a manifest/hash push tool pair over MCP
  with base64 file chunks); 3 = a `host` parameter forwarding Build/RunTest through an MCP client over `ssh` stdio. For edits on the
  host use separate worktrees on branches, never the mirror.

## Problem

Heavy builds and test runs occupy this box. Host 112 (192.168.1.112, Windows, dotnet SDK 10.0.405, key login
from this box works; see memory `reference_remote_test_host_112`) is configured in Visual Studio as a remote
test environment (`testEnvironments.json`, SSH). Claude has no way to use it: `Build` and `RunTest` only run
locally. No source doc; started from an owner request in chat on 2026-12-15.

## Decision

Log (newest last):

- 2026-12-15 Intake Q1 purpose: offload heavy runs (not a second-environment check). A remote run must report
  the same result DTOs a local run would.
- 2026-12-15 Intake Q2 working tree: a remote run includes this box's uncommitted edits and untracked files.
- 2026-12-15 Intake Q3 remote checkout: a dedicated git worktree on the host, created and reset by the tool;
  never the owner's Visual Studio working files at `C:\Users\Andrew\source\repos\RoslynSentinel`.
- 2026-12-15 Known: host config lives in a JSON file in the repo (owner request); `host` is an optional
  parameter on `Build` and `RunTest`; no `host` = unchanged local behaviour.

- 2026-12-15 Q6 architecture: B. A second RoslynSentinel MCP server runs on host 112 over `ssh` stdio and is
  registered with Claude as its own server (tool prefix names the host), plus a sync script and a repo-tracked
  hosts JSON (`scripts/remote-hosts.json`, read by the sync/deploy script). No `host` parameter and no engine
  seam in Build/RunTest (options A and C dropped; C stays a later growth path via `SubAgentChildServerLauncher`).
  This supersedes the "`host` parameter" line above; Q2 (JSON location) now concerns the script, Q5 (hook scope)
  concerns the second server's `.*__RunTest` tools, P3/P4 are moot (the remote server kills its own children and
  keeps TRX files local to the host).

## Probe results (2026-12-15, scratch `..\RoslynSentinel-ScratchDir\plan_design_remote_host\`)

- Deploy: local build output `RoslynSentinelInstances\builds\e0685d9d\Advanced` (137 files, 44.8 MB) copied by
  `scp -r` to `C:\Users\Andrew\RoslynSentinelRemote\server\e0685d9d` in 2.6 s; host has runtimes 10.0.15/16 and
  11.0.0 plus SDK 10.0.405, git 2.56.0.windows.4; the apphost exe is not self-contained but the runtime exists.
- Stdio over ssh works: `ssh -T -o BatchMode=yes 192.168.1.112 "<exe> --transport=stdio --tools=Build,RunTest,LoadSolution,GetLargeResult,McpServerStatus"`
  answered `initialize` in 1.3 s, `tools/list` returned exactly those 5 tools, stdout was clean, the server exited
  code 0 within 0.2 s of stdin close (script: `probe-ssh-stdio.ps1`).
- Sync (P1): `git push` over `ssh://192.168.1.112/C:/...` FAILS (git single-quotes the path and the host's cmd shell
  keeps the quotes). Bundle route works: snapshot commit via temporary index (`GIT_INDEX_FILE`, `git read-tree HEAD`,
  `git add -A`, `git write-tree`, `git commit-tree -p HEAD`; includes untracked and peer sessions' edits, excludes
  ignored files), `git bundle create` (first sync: 36.7 MB, 4 s), `scp` 1 s, remote `git fetch <bundle>
  refs/roslynsentinel/snapshot:...` plus `git checkout -q --force --detach <snap>`: whole first sync about 11 s, remote
  HEAD equalled the snapshot commit. Remote repo is a separate `git init` at
  `C:\Users\Andrew\RoslynSentinelRemote\trees\RoslynSentinel` (not the owner's checkout; local `.git` is 75 MB, so a
  separate repo costs little) with `core.autocrlf true` (same as this box).
  Not yet done: incremental bundle (`^<last synced>`), remote status clean check, then start the remote server with
  `--solution` on the synced tree and run `Build`/`RunTest` through it (P2), and whether Claude Code accepts `ssh`
  as a stdio server command.
- Leftovers on host 112 from the probes (safe to delete): `C:\Users\Andrew\RoslynSentinelRemote\` (server copy,
  bundle, tree repo). Leftover locally: `%TEMP%\rs-snapshot.bundle`, `%TEMP%\rs-snap.txt`.

## Grounding (2026-12-15, explore-tier2; anchors verified against HEAD 784649f3e)

- Tools: `WorkspaceTools.cs` (Tools.Basic, 426 lines) `BuildTool` 249-263, `RunTestTool` 265-284; service
  `WorkspaceBuildTestService` (523 lines); engines in `RoslynSentinel.Engines.BuildTest`: `BuildEngine` (446),
  `TestRunEngine` (1142).
- Exactly two process-launch sites: `BuildEngine.cs:383`, `TestRunEngine.cs:942`, both
  `ChildProcessCapture.RunAsync(new ChildProcessRequest("dotnet", ...))` (static, Common, no interface).
- Local-filesystem coupling a remote run must bypass: TRX (`--logger trx`, `ParseTrx(path)` reads a local file,
  `TestRunEngine.cs:898,1085`), temp TRX path, `TestRunFileStore` (`.roslynsentinel/testruns`), `BuildIsolation`
  artifacts path, `File.Exists(solutionPath)`, `RepoWorktrees` (HEAD read).
- Absolute paths in results: `DiagnosticInfo.FilePath` (from `BuildEngine.ParseDiagnostics`, static and pure),
  stack traces, output tails. `WirePathRewriter` only relativizes paths under the local solution root, so host
  paths would pass through; translation must happen before the response filter. Untranslated paths would also
  silently skip `WithForeignWriterFindings` and `WithUnrestoredProjectFindingsAsync`.
- Precedent: `repoPath` runs the same engines in another worktree (`RepoWorktrees.MapToWorktree`); `Build`
  refuses `repoPath` with `quickBuild` (`WorkspaceBuildTestService.cs:363-368`).
- Config precedent: `scripts/eval-hosts.json` + `EvalHostTable` (copied to output by 5 csprojs, read from
  `AppContext.BaseDirectory`; tests `EvalHostTests`, `ShippedEvalHostTableTests`). Name collision: eval-hosts
  already has `machine: "112"` for LM backends on the same box (hypothesis: remote runs compete for CPU/RAM).
- No SSH/remote abstraction exists; `ssh.exe`, `scp.exe`, `tar.exe` exist on this box. `GitEngine` (>4000 lines,
  do not add to it) has worktree/diff/push, all local.
- Schema budget: `ClaudeLeanSchemaBudgetTests` Advanced/Basic budgets both 52508, last report headroom 0
  (report 18 h old); adding `host` raises the constants (convention: measured + 200). Also regenerate
  `architecture_tools.md`, `configuration.md` (if a StartupSetting is added), goldens `_catalog.json` (Harness,
  ModelEval), `ToolParams` descriptions. Hook `enforce-test-scope.ps1:317-319` refuses blank-filter solution
  runs and does not know `host`.
- Overlaps: `plan_runtest_affected_selection.md` (DRAFT; same RunTest parameters, service and `RunAsync`; its
  anchors are stale), `plan_concurrent_runtest_solution_scope.md` (IN PROGRESS, Steps 12-13 open, same
  `RunAsync`), TODO item on test-host-crash reporting in `RunOneProjectAsync`. Prior art for remote execution: none.
- Timeout/cancel: `ChildProcessCapture` kills only the local process tree; a local `ssh.exe` kill does not
  necessarily stop the remote `dotnet` (probe).

## Current design

Not yet written (phase 4).

## Execution rules

To be written (phase 7).

## Steps

To be written (phase 7).

## Out of scope

- A second-environment (OS/SDK parity) check (Intake Q1).

## Risks and open decisions

Question inventory (numbers fixed for the session):

Owner decisions:
- Q6 (raised 2026-12-15, reopens the whole shape; settle first) Architecture: A = SSH-exec `dotnet` from the
  engines behind a `host` parameter (grounding above); B = a second RoslynSentinel MCP server on the host, run
  over `ssh` stdio and registered with Claude as its own server, plus a sync script; C = the local server forwards
  Build/RunTest to a remote server through an MCP client. Q2, Q3, Q5, P3, P4 change with the answer.
  Facts for B/C (explore-tier2, 2026-12-15): server has `--transport=stdio|http`, `--tools=`/`--toolset=` surface
  restriction, `--solution`, `--working-dir`; HTTP has no auth/TLS (loopback default, `--bind=any` exposes the
  full tool surface); server exits when stdin closes (ssh death = clean stop); launcher `roslynsentinel-mcp-launch.ps1`
  is local-only (builds per commit, needs git+dotnet on host); build output is not self-contained (needs host
  runtime + SDK, 112 has 10.0.405); `SubAgentChildServerLauncher` is an in-repo stdio MCP client pattern; no HTTP
  client in production code; remote workspace follows disk changes via FileSystemWatcher (no LoadSolution per sync);
  hooks matching `.*__RunTest` (`.claude/settings.json:59`) would apply to a second server's tools. Not checked:
  Claude Code accepting `ssh` as a stdio command, clean stdout over ssh on 112, deploy size.
- Q1 Order against `plan_concurrent_runtest_solution_scope` (Steps 12-13 open) and `plan_runtest_affected_selection`.
- Q2 Where the hosts JSON lives and is read from (loaded repo root vs shipped with the server like eval-hosts).
- Q3 Sync mechanism for the working tree (snapshot commit pushed to a ref vs patch apply vs file copy).
- Q4 Remote checkout: confirm a worktree attached to the owner's repo on the host (shares objects, cheap first sync) vs a separate clone.
- Q5 Does a remote run stay under the solution-wide-run refusal (hook and CLAUDE.md rule) or is it exempt.

Probes / investigations:
- P1 Push of a snapshot commit over SSH into the host repo works (URL form, git on the SSH PATH).
- P2 `dotnet build` and a fast `dotnet test` of this repo work on host 112 (restore, SDK, time vs local; quoting `--filter` through cmd).
- P3 Killing the local ssh.exe on timeout/cancel: does the remote dotnet tree die; if not, the cheapest safe kill.
- P4 Fetching the TRX back (scp vs `type` over ssh).
- I1 Edits made through the server tools are on disk when a run starts (so syncing from disk is faithful).

Implementer defaults (to be written into steps): refuse `quickBuild` and `repoPath` with `host` (fact + TODO); `host`
visible in the lean schema, budget raised measured + 200; one remote run per host at a time (typed busy error);
boundary path translator before parsing; result carries host name and snapshot commit (`WorktreeCommit`,
`OtherData`); unreachable host fails with facts and options, never silently falls back to local; ssh with
`BatchMode=yes` and a connect timeout; `timeoutSeconds` bounds the remote dotnet run, sync has its own limit.

Low-likelihood edges (refuse with a fact + TODO): host SDK mismatch, remote disk full, host `core.autocrlf`
mismatch, tests needing ignored/untracked-ignored files, `host` with `useScratchDir`.
