# `SubAgent` launch fails: child server build exits 1 with 0 errors

**Status:** RESOLVED 2026-12-25. Root cause traced to source; fixed in the commit that adds this file.

## Resolution

- Root cause: the server process carries the MSBuildLocator pins (`MSBUILD_EXE_PATH`, `MSBuildSDKsPath` and others).
  `SubAgentChildServerLauncher.RunProcessAsync` started `dotnet build` with the inherited environment. `BuildEngine`,
  `TestRunEngine`, `SolutionRestore` and `TestInstanceLauncher` already remove the pins with `MsBuildPins`.
- Fix: the launcher removes them for every child process it starts, and for the child server itself. The same helper
  switches node reuse off, so no worker nodes are left behind.
- Test: `SubAgentLaunchTests.RunProcessAsync_ChildDoesNotInheritMsBuildPins_AndDisablesNodeReuse`, red before the fix.
- Not caused by the move to `RoslynSentinel.SubAgent.Harness`: the launcher never removed the pins.

## What was being attempted

Step 8 (live smoke) of [plan_subagent_layering_phase6f](../../plans/closed/plan_subagent_layering_phase6f.md): one `SubAgent`
call with `hostAlias: 112u` on server build 4de0ace6b.

## The exact symptom

```
BuildFailed: Building the worktree's RoslynSentinel server failed (exit code 1). The base ref may not compile; try a different baseBranch.
Build FAILED.
    0 Warning(s)
    0 Error(s)
Time Elapsed 00:00:07.43
MSBuild server unavailable: could not connect to the server within the timeout window; the server may have failed to start. Falling back to an in-process build.
```

The build left 191 idle MSBuild nodes (`/nodeReuse:true`) running. They were stopped by hand. The run folder kept its
`Worktree` files although git no longer listed the worktree.

## Why this matters

The error text blames the base ref, which was fine. The launcher tests replace the build with a fake, so only a live call
showed the failure.
