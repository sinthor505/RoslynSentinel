<#
.SYNOPSIS
  Mirrors this working tree (committed + uncommitted + untracked, not ignored) to a remote SSH host and,
  with -Deploy, installs a RoslynSentinel server build there so Claude can use it as a second MCP server.

.DESCRIPTION
  Stage 1 of docs/current/plans/plan_remote_host_build_and_runtest.md. Hosts come from scripts/remote-hosts.json.
  Sync: snapshot commit of the working tree (temporary index, nothing touches your index or branches), git bundle
  (incremental after the first sync), scp, then fetch and checkout --force --detach in <remoteRoot>\tree. The tree is
  a one-way mirror: never edit there. `git push` over an ssh URL does not work against a cmd-shell Windows host
  (git single-quotes the path), hence the bundle.
  Deploy: copies a built Server.Advanced output to <remoteRoot>\server\<name>, points current.txt at it and writes
  start-server.cmd, the command a stdio MCP entry runs over ssh.

.EXAMPLE
  pwsh scripts\Sync-RemoteHost.ps1                 # sync to the default host
  pwsh scripts\Sync-RemoteHost.ps1 -Deploy         # also deploy the newest local server build
  pwsh scripts\Sync-RemoteHost.ps1 -ShowMcpEntry   # print the .mcp.json entry for the host
#>
[CmdletBinding()]
param(
    [string]$HostAlias,
    [switch]$Deploy,
    [string]$ServerBuild,
    [switch]$ShowMcpEntry
)
$ErrorActionPreference = 'Stop'
$repo = (git -C $PSScriptRoot rev-parse --show-toplevel).Trim()
$cfg = Get-Content (Join-Path $PSScriptRoot 'remote-hosts.json') -Raw | ConvertFrom-Json
$hostCfg = if ($HostAlias) { $cfg.hosts | Where-Object alias -eq $HostAlias } else { $cfg.hosts | Where-Object { $_.default } | Select-Object -First 1 }
if (-not $hostCfg) { throw "No host '$HostAlias' in scripts/remote-hosts.json (aliases: $(($cfg.hosts | ForEach-Object alias) -join ', '))." }
$sshTarget = $hostCfg.ssh
$root = $hostCfg.remoteRoot.TrimEnd('\')
$tree = "$root\tree"
$rootFwd = $root -replace '\\', '/'
$startCmd = "$root\start-server.cmd"

function Invoke-Remote([string]$Command, [switch]$AllowFail) {
    $out = & ssh -T -o BatchMode=yes -o ConnectTimeout=10 $sshTarget $Command 2>&1
    if ($LASTEXITCODE -ne 0 -and -not $AllowFail) { throw "ssh '$Command' failed ($LASTEXITCODE): $out" }
    return $out
}
function Copy-ToRemote([string]$Local, [string]$RemoteFwd, [switch]$Recurse) {
    $a = @('-q', '-o', 'BatchMode=yes'); if ($Recurse) { $a += '-r' }
    & scp @a $Local "${sshTarget}:$RemoteFwd"
    if ($LASTEXITCODE -ne 0) { throw "scp $Local -> $RemoteFwd failed ($LASTEXITCODE)" }
}

if ($ShowMcpEntry) {
    $entry = [ordered]@{
        type = 'stdio'; command = 'ssh'
        args = @('-T', '-o', 'BatchMode=yes', '-o', 'ServerAliveInterval=30', $sshTarget, $startCmd)
        startup_timeout_sec = 90
    }
    [ordered]@{ "remote_$($hostCfg.alias)" = $entry } | ConvertTo-Json -Depth 5
    return
}

$sw = [Diagnostics.Stopwatch]::StartNew()
Invoke-Remote "if not exist $tree\.git (mkdir $tree & git -C $tree init -q & git -C $tree config core.autocrlf true) & echo ok" | Out-Null

# 1. snapshot commit of the working tree via a temporary index
$idx = Join-Path ([IO.Path]::GetTempPath()) "rs-sync-index-$PID"
$env:GIT_INDEX_FILE = $idx
try {
    git -C $repo read-tree HEAD | Out-Null
    git -C $repo add -A 2>$null
    $newTree = (git -C $repo write-tree).Trim()
} finally { Remove-Item Env:GIT_INDEX_FILE -ErrorAction SilentlyContinue; Remove-Item $idx -ErrorAction SilentlyContinue }
$head = (git -C $repo rev-parse HEAD).Trim()
$headTree = (git -C $repo rev-parse 'HEAD^{tree}').Trim()
$dirty = $newTree -ne $headTree
$last = ((Invoke-Remote "git -C $tree rev-parse -q --verify refs/roslynsentinel/snapshot" -AllowFail) | Out-String).Trim()
$lastTree = if ($last -match '^[0-9a-f]{40}$') { ((git -C $repo rev-parse "$last^{tree}" 2>$null) | Out-String).Trim() } else { '' }
# Same tree as the last synced snapshot: reuse that commit so an unchanged tree transfers nothing.
$snap = if ($lastTree -eq $newTree) { $last } elseif ($dirty) { (git -C $repo commit-tree $newTree -p $head -m "roslynsentinel remote snapshot of $head").Trim() } else { $head }

# 2. transfer only what the host lacks
$remoteHead = ((Invoke-Remote "git -C $tree rev-parse -q --verify HEAD" -AllowFail) | Out-String).Trim()
$bytes = 0
if ($last -ne $snap) {
    git -C $repo update-ref refs/roslynsentinel/snapshot $snap
    $bundle = Join-Path ([IO.Path]::GetTempPath()) "rs-sync-$PID.bundle"
    $revs = @('refs/roslynsentinel/snapshot')
    if ($last -match '^[0-9a-f]{40}$' -and (git -C $repo cat-file -t $last 2>$null) -eq 'commit') { $revs += "^$last" }
    git -C $repo bundle create $bundle @revs 2>&1 | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "git bundle create failed for $($revs -join ' ')" }
    $bytes = (Get-Item $bundle).Length
    Copy-ToRemote $bundle "$rootFwd/sync.bundle"
    Remove-Item $bundle
    Invoke-Remote "git -C $tree fetch -q --force $root\sync.bundle refs/roslynsentinel/snapshot:refs/roslynsentinel/snapshot & del $root\sync.bundle" | Out-Null
}
if ($remoteHead -ne $snap) {
    Invoke-Remote "git -C $tree checkout -q --force --detach $snap" | Out-Null
}
$check = ((Invoke-Remote "git -C $tree rev-parse HEAD") | Out-String).Trim()
if ($check -ne $snap) { throw "Remote HEAD $check is not the snapshot $snap after sync." }
$status = @(Invoke-Remote "git -C $tree status --short")

# 3. optional server deploy
$deployed = $null
if ($Deploy) {
    if (-not $ServerBuild) {
        $instances = if ($env:ROSLYNSENTINEL_INSTANCES_ROOT) { $env:ROSLYNSENTINEL_INSTANCES_ROOT } else { Join-Path $env:USERPROFILE 'RoslynSentinelInstances' }
        $newest = Get-ChildItem (Join-Path $instances 'builds') -Directory | Where-Object { Test-Path (Join-Path $_.FullName 'Advanced\RoslynSentinel.Server.Advanced.exe') } |
            Sort-Object LastWriteTime -Descending | Select-Object -First 1
        if (-not $newest) { throw "No local server build under $instances\builds; pass -ServerBuild <dir containing RoslynSentinel.Server.Advanced.exe>." }
        $ServerBuild = Join-Path $newest.FullName 'Advanced'
    }
    $name = (Split-Path (Split-Path $ServerBuild -Parent) -Leaf)
    if (-not (Test-Path (Join-Path $ServerBuild 'RoslynSentinel.Server.Advanced.exe'))) { throw "$ServerBuild has no RoslynSentinel.Server.Advanced.exe." }
    $exists = ((Invoke-Remote "if exist $root\server\$name\RoslynSentinel.Server.Advanced.exe (echo yes) else (echo no)") | Out-String).Trim()
    if ($exists -ne 'yes') {
        Invoke-Remote "if not exist $root\server mkdir $root\server" | Out-Null
        Copy-ToRemote $ServerBuild "$rootFwd/server/$name" -Recurse
    }
    $tmp = Join-Path ([IO.Path]::GetTempPath()) "rs-sync-files-$PID"
    New-Item -ItemType Directory $tmp | Out-Null
    try {
        [IO.File]::WriteAllText("$tmp\current.txt", $name)
        $tools = ($hostCfg.tools -join ',')
        $lines = @('@echo off', 'set /p RSV=<"%~dp0current.txt"',
            "`"%~dp0server\%RSV%\RoslynSentinel.Server.Advanced.exe`" --transport=stdio --tools=$tools --solution=`"%~dp0tree\$($hostCfg.solution)`" %*")
        [IO.File]::WriteAllText("$tmp\start-server.cmd", ($lines -join "`r`n") + "`r`n")
        Copy-ToRemote "$tmp\current.txt" "$rootFwd/current.txt"
        Copy-ToRemote "$tmp\start-server.cmd" "$rootFwd/start-server.cmd"
    } finally { Remove-Item $tmp -Recurse -Force }
    $deployed = $name
}

[pscustomobject]@{
    host = $hostCfg.alias; snapshot = $snap; baseHead = $head; includesUncommitted = $dirty
    transferredBytes = $bytes; remoteStatusLines = $status.Count; deployedServer = $deployed
    seconds = [math]::Round($sw.Elapsed.TotalSeconds, 1)
} | ConvertTo-Json
