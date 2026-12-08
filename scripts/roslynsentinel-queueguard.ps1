# Dot-sourced by roslynsentinel-modeleval.ps1: refuses a direct run while the eval queue is using the same machine.
# A model server has one slot, so the second source of requests waits in its queue and that wait counts against the
# run's wall-clock caps.
# TODO: one-way only - the queue does not see a direct run, so a test already running when a worker starts still shares the host.

function Assert-EvalHostNotQueued {
    param(
        [Parameter(Mandatory)][string]$Machine,
        [switch]$IgnoreQueue
    )

    # The queue's own runs carry the job id; they are the queue using the host.
    if ($IgnoreQueue -or $env:ROSLYNSENTINEL_EVALQUEUE_JOB) { return }

    # Same default as roslynsentinel-evalqueue.ps1 -QueueRoot.
    $queueRoot = $env:ROSLYNSENTINEL_EVALQUEUE_ROOT
    if (-not $queueRoot) { $queueRoot = Join-Path $env:LOCALAPPDATA 'RoslynSentinel\evalqueue' }
    $hostDir = Join-Path $queueRoot $Machine
    $lockPath = Join-Path $hostDir 'worker.lock'
    if (-not (Test-Path -LiteralPath $lockPath)) { return }

    # The worker holds worker.lock open for writing for its whole life (Test-WorkerAlive in the queue script).
    try {
        $probe = [System.IO.File]::Open($lockPath, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Write, [System.IO.FileShare]::Read)
        $probe.Dispose()
        return
    }
    catch [System.IO.IOException] { }

    $jobs = @(Get-ChildItem -LiteralPath (Join-Path $hostDir 'jobs') -Filter '*.json' -ErrorAction SilentlyContinue | ForEach-Object {
            # A job file can be mid-rewrite; the detail is informational only, so skip an unreadable one.
            try { Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json } catch { }
        })
    $active = @($jobs | Where-Object { $_.state -in @('Building', 'Running') })
    $queued = @($jobs | Where-Object { $_.state -eq 'Queued' }).Count
    $activeText = if ($active.Count -gt 0) {
        (@($active | ForEach-Object { "job $($_.id) ($($_.test), session $($_.session), $($_.state))" })) -join '; '
    }
    else { 'no job building or running at this moment' }

    throw @"
Refused: the eval queue is using machine '$Machine'.
Facts: a queue worker holds $lockPath; $activeText; $queued job(s) queued. A model server has one slot, so a direct run's requests would wait behind the queue's and that wait counts against the wall-clock caps.
Options: (a) submit this run through scripts\roslynsentinel-evalqueue.ps1 submit; (b) wait until 'roslynsentinel-evalqueue.ps1 status -HostAddress $Machine' shows nothing running or queued; (c) pass -IgnoreQueue to share the host anyway.
"@
}
