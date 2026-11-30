# Worktree check for Test-GuidanceHygiene.ps1 (TODO #14): the default memory dir must resolve via the main checkout,
# so a run from a git worktree finds the same memory dir as a run from the main checkout.
#
# Run:  pwsh -NoProfile -File scripts\Test-GuidanceHygiene.Tests.ps1
#       (exit code 0 = all passed, 1 = at least one failure)
#
# Plain assert script, same style as Get-ThinkingArmTable.Tests.ps1. The hygiene script is run as a child pwsh
# process. The worktree (git worktree add --detach of HEAD) is created under the scratch root and removed in a
# finally block. No files are written inside the repo.

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'roslynsentinel-scratch.ps1')

$script:failures = 0
function Assert-That([bool]$Condition, [string]$Name) {
    if ($Condition) { Write-Host "PASS  $Name" }
    else { Write-Host "FAIL  $Name"; $script:failures++ }
}

$repo = Split-Path -Parent $PSScriptRoot
$hygieneScript = Join-Path $PSScriptRoot 'Test-GuidanceHygiene.ps1'
$scratch = Get-RoslynSentinelScratchRoot -RepoRoot $repo
New-Item -ItemType Directory -Path $scratch -Force | Out-Null
$wt = Join-Path $scratch ('guidance-wt-' + [guid]::NewGuid().ToString('N'))

# Runs the hygiene script in a child pwsh; -RepoRoot is passed only when $Root is given.
function Invoke-Hygiene([string]$Root) {
    if ($Root) { $out = & pwsh -NoProfile -File $hygieneScript -RepoRoot $Root 2>&1 | Out-String }
    else { $out = & pwsh -NoProfile -File $hygieneScript 2>&1 | Out-String }
    return [pscustomobject]@{ Code = $LASTEXITCODE; Out = $out }
}

# The SIZE section line that reports the memory file count, e.g. "memory files: 40 (120 KB)".
function Get-MemoryLine([string]$Out) { ([regex]::Match($Out, '(?m)^memory files: .*$')).Value.Trim() }

try {
    # (a) Auto-resolution from the main checkout.
    $main = Invoke-Hygiene $null
    Assert-That ($main.Code -eq 0) "MainCheckout: child exit code is 0 (actual $($main.Code))"
    Assert-That ($main.Out -match '== SIZE') 'MainCheckout: output contains the SIZE section'
    $mainMem = Get-MemoryLine $main.Out
    Assert-That ($mainMem -ne '') "MainCheckout: memory files line present (actual '$mainMem')"

    # (b) Same script, pointed at a worktree of HEAD; the memory dir must still resolve via the main checkout.
    & git -C $repo worktree add --detach $wt HEAD *>&1 | Out-Null
    Assert-That ($LASTEXITCODE -eq 0) "Worktree: git worktree add succeeded (exit $LASTEXITCODE)"
    if ($LASTEXITCODE -eq 0) {
        $wtRun = Invoke-Hygiene $wt
        Assert-That ($wtRun.Code -eq 0) "Worktree: child exit code is 0 (actual $($wtRun.Code))"
        Assert-That ($wtRun.Out -notmatch 'No memory dir found') 'Worktree: no "No memory dir found" error'
        Assert-That ($wtRun.Out -match '== SIZE') 'Worktree: output contains the SIZE section'
        $wtMem = Get-MemoryLine $wtRun.Out
        Assert-That ($mainMem -ne '' -and $wtMem -eq $mainMem) "Worktree: memory files line equals main checkout (main '$mainMem', worktree '$wtMem')"
    }
}
finally {
    if (Test-Path -LiteralPath $wt) { & git -C $repo worktree remove --force $wt *>&1 | Out-Null }
}

if ($script:failures -gt 0) {
    Write-Host "$($script:failures) assertion(s) failed."
    exit 1
}
Write-Host 'All Test-GuidanceHygiene assertions passed.'
exit 0
