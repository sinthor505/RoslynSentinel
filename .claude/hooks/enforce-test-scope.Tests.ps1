# Test suite for enforce-test-scope.ps1.
#
# Run:  pwsh -NoProfile -File .claude/hooks/enforce-test-scope.Tests.ps1
#
# Exit 2 from the hook means DENY. No command in a case is ever executed; it is only piped to the hook as JSON.
# Every case runs a copy of the hook in a temp repo root with a temp journal dir, so the real repo's
# approval file is never consumed and the real journal is never written.

# Not 'Stop': under Windows PowerShell 5.1 a denying hook's stderr would become a terminating error.
$ErrorActionPreference = 'Continue'

$root = Join-Path ([System.IO.Path]::GetTempPath()) ('rs-testscope-' + [guid]::NewGuid().ToString('N'))
$hookDir = Join-Path $root '.claude\hooks'
$journalDir = Join-Path $root 'journal'
$approval = Join-Path $root '.roslynsentinel\allow-full-run'
New-Item -ItemType Directory -Path $hookDir, $journalDir, (Split-Path $approval -Parent) -Force | Out-Null
$hook = Join-Path $hookDir 'enforce-test-scope.ps1'
Copy-Item (Join-Path $PSScriptRoot 'enforce-test-scope.ps1') $hook -Force
$previousJournalDir = $env:ROSLYNSENTINEL_JOURNAL_DIR
$env:ROSLYNSENTINEL_JOURNAL_DIR = $journalDir
$session = 'testscope-' + [guid]::NewGuid().ToString('N')

$script:passed = 0
$script:failed = 0

function Assert([string]$name, [bool]$ok, [string]$detail = '') {
    if ($ok) { $script:passed++ }
    else { $script:failed++; Write-Host "FAIL: $name $detail" }
}

function Invoke-Raw([string]$stdin) {
    $script:lastOut = ($stdin | & powershell.exe -NoProfile -ExecutionPolicy Bypass -File $hook 2>&1 | ForEach-Object { "$_" }) -join "`n"
    return $LASTEXITCODE
}

function Invoke-Tool([string]$tool, [hashtable]$toolInput, [hashtable]$extra = @{}) {
    $payload = @{ session_id = $session; tool_name = $tool; tool_input = $toolInput }
    foreach ($k in $extra.Keys) { $payload[$k] = $extra[$k] }
    return Invoke-Raw ($payload | ConvertTo-Json -Compress -Depth 5)
}

$runTest = 'mcp__root_roslyn_sentinel_advanced_stdio__RunTest'
function Test-RunTest([string]$name, [int]$expected, [hashtable]$toolInput) {
    $code = Invoke-Tool $runTest $toolInput
    Assert $name ($code -eq $expected) "(exit $code, expected $expected)"
}
function Test-Command([int]$expected, [string]$command, [string]$tool = 'PowerShell') {
    $code = Invoke-Tool $tool @{ command = $command }
    Assert "$tool $command" ($code -eq $expected) "(exit $code, expected $expected)"
}

try {
    # --- RunTest
    Test-RunTest 'solution, no filter, full' 2 @{ scope = 'solution'; suite = 'full' }
    Test-RunTest 'scope unset, suite unset, no filter' 2 @{ reason = 'x' }
    Test-RunTest 'solution, blank filter, fast' 2 @{ scope = 'solution'; suite = 'fast'; filter = ' ' }
    Test-RunTest 'project, full' 0 @{ scope = 'project'; scopeName = 'RoslynSentinel.Tests.Git'; suite = 'full' }
    Test-RunTest 'solution, filter set' 0 @{ scope = 'solution'; filter = 'FullyQualifiedName~Foo' }
    $code = Invoke-Tool $runTest @{ scope = 'solution' } @{ agent_id = 'a1'; agent_type = 'implementer' }
    Assert 'subagent refused' ($code -eq 2) "(exit $code)"

    # --- Invoke-WorktreeTests
    $wt = 'pwsh -File scripts/Invoke-WorktreeTests.ps1 -WorktreeRoot c:\tmp\rs-testtrees -Ref HEAD'
    Test-Command 2 "$wt -Suite full"
    Test-Command 0 "$wt -Suite full -Projects RoslynSentinel.Tests.Git,RoslynSentinel.Tests.Server"
    Test-Command 0 "$wt -Suite full -Filter `"FullyQualifiedName~Foo`""
    Test-Command 0 $wt
    Test-Command 0 "$wt -Suite fast"
    Test-Command 2 'pwsh -NoProfile -File scripts/Invoke-WorktreeTests.ps1 -Suite full'
    Test-Command 2 'powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts\Invoke-WorktreeTests.ps1 -Suite full'
    Test-Command 2 'pwsh -NoProfile -File scripts/Invoke-WorktreeTests.ps1 -Suite full' 'Bash'
    Test-Command 2 '& .\scripts\Invoke-WorktreeTests.ps1 -Suite:full'
    Test-Command 2 'pwsh -NoProfile -Command "& scripts/Invoke-WorktreeTests.ps1 -Suite full"'
    Test-Command 2 'cd c:/repo && pwsh -File scripts/Invoke-WorktreeTests.ps1 -Suite full 2>&1 | tail -5' 'Bash'
    Test-Command 2 "pwsh -File scripts/Invoke-WorktreeTests.ps1 -Suite full`nGet-Item x -Filter *.trx"
    Test-Command 0 "pwsh -File scripts/Invoke-WorktreeTests.ps1 -Suite full ```n  -Filter `"FullyQualifiedName~Foo`""
    Test-Command 0 "pwsh -File scripts/Invoke-WorktreeTests.ps1 -Suite full \`n  -Filter `"FullyQualifiedName~Foo`"" 'Bash'

    # --- Test-Parallel
    Test-Command 2 'scripts/Test-Parallel.ps1'
    Test-Command 0 'scripts/Test-Parallel.ps1 -Filter "FullyQualifiedName~Foo"'
    Test-Command 2 "scripts/Test-Parallel.ps1`nGet-ChildItem . -Filter *.trx"

    # --- build.ps1
    Test-Command 2 'scripts/build.ps1 -Flavor Solution -Mode Both'
    Test-Command 0 'scripts/build.ps1 -Flavor Solution -Mode Both -Fast'
    Test-Command 0 'scripts/build.ps1 -Flavor Solution'
    Test-Command 0 '& scripts/build.ps1 -Flavor Solution'
    Test-Command 2 '& scripts/build.ps1 -Flavor Solution -Mode Test'
    Test-Command 2 'pwsh -NoProfile -File scripts/build.ps1 -Flavor Solution -Mode Test'
    Test-Command 2 "scripts/build.ps1 -Flavor Solution -Mode Both`nWrite-Output -Fast"

    # --- dotnet test
    Test-Command 2 'dotnet test RoslynSentinel.slnx'
    Test-Command 2 'dotnet test "c:\repo\RoslynSentinel.sln" -c Debug' 'Bash'
    Test-Command 0 'dotnet test RoslynSentinel.slnx --filter "FullyQualifiedName~Foo"'
    Test-Command 0 'dotnet test x.csproj'
    Test-Command 0 'dotnet test -c Debug --no-build'
    Test-Command 0 'dotnet build RoslynSentinel.slnx'
    Test-Command 2 "dotnet test RoslynSentinel.slnx`ndotnet test x.csproj --filter Foo"
    Test-Command 0 "dotnet test RoslynSentinel.slnx \`n  --filter Foo" 'Bash'

    # --- Mentions, not invocations
    Test-Command 0 'Get-Content scripts/Test-Parallel.ps1'
    Test-Command 0 'Select-String ''build.ps1'' docs/current/TODO.md'
    Test-Command 0 'Select-String -Pattern "Invoke-WorktreeTests.ps1 -Suite full" -Path CLAUDE.md'
    Test-Command 0 'Write-Host "run scripts/Test-Parallel.ps1 later"'
    Test-Command 0 'echo "dotnet test RoslynSentinel.slnx"' 'Bash'
    Test-Command 0 'grep -n "build.ps1 -Mode Both" CLAUDE.md' 'Bash'
    Test-Command 0 'cat scripts/Test-Parallel.ps1 | head -20' 'Bash'
    Test-Command 0 "cat >> notes.md <<'EOF'`nscripts/Test-Parallel.ps1`nEOF" 'Bash'
    Test-Command 0 "Set-Content notes.md @'`nscripts/Test-Parallel.ps1`n'@"
    Test-Command 0 '# scripts/Test-Parallel.ps1'

    # --- Approval file (one-shot)
    Set-Content -LiteralPath $approval -Value ''
    Test-RunTest 'allowed call with approval present' 0 @{ scope = 'project'; scopeName = 'x' }
    Assert 'approval kept by an allowed call' (Test-Path -LiteralPath $approval)

    Get-ChildItem -LiteralPath $journalDir -File | Remove-Item -Force
    Test-RunTest 'refused shape with approval' 0 @{ scope = 'solution' }
    Assert 'approval consumed' (-not (Test-Path -LiteralPath $approval))
    $bypass = @(Get-Content -LiteralPath (Join-Path $journalDir 'hook-bypass.jsonl') -ErrorAction SilentlyContinue)
    Assert 'one approval log line' ($bypass.Count -eq 1) "($($bypass.Count) lines)"
    Assert 'approval log source' ($bypass.Count -eq 1 -and ($bypass[0] | ConvertFrom-Json).source -eq 'test-scope-approval')
    $realLog = Join-Path $PSScriptRoot '..\journal\hook-bypass.jsonl'
    $leaked = (Test-Path -LiteralPath $realLog) -and [bool](Select-String -LiteralPath $realLog -SimpleMatch $session -Quiet)
    Assert 'nothing in the real journal' (-not $leaked)

    # --- Refusal text and log
    Test-RunTest 'refused again after the approval was consumed' 2 @{ scope = 'solution' }
    Assert 'refusal prefix' ($script:lastOut.StartsWith('BLOCKED by test-scope policy: ')) "($($script:lastOut))"
    $blocks = @(Get-Content -LiteralPath (Join-Path $journalDir 'hook-blocks.jsonl') -ErrorAction SilentlyContinue)
    Assert 'one block log line' ($blocks.Count -eq 1) "($($blocks.Count) lines)"
    Assert 'block log policy' ($blocks.Count -eq 1 -and ($blocks[0] | ConvertFrom-Json).policy -eq 'test-scope')

    # --- Fail open
    foreach ($bad in @('', 'not json {')) {
        $code = Invoke-Raw $bad
        Assert "fail open on '$bad'" ($code -eq 0) "(exit $code)"
    }
}
finally {
    $env:ROSLYNSENTINEL_JOURNAL_DIR = $previousJournalDir
    Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host "$($script:passed) passed, $($script:failed) failed"
if ($script:failed -gt 0) { exit 1 }
exit 0
