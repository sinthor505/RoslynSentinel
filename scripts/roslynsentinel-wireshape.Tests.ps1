# Regression check for roslynsentinel-wireshape.ps1 (step 10: single-data shape back to the default envelope).
#
# Run:  pwsh -NoProfile -File scripts\roslynsentinel-wireshape.Tests.ps1
#       (exit code 0 = all passed, 1 = at least one failure)
#
# Plain assert script, same style as eval-review\EvalRunReader.Tests.ps1. Golden files under
# RoslynSentinel.Tests.Server\Resources\Golden\wire are used when present; the inline samples always run.

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'roslynsentinel-wireshape.ps1')

$script:passes = 0
$script:failures = 0
function Assert-That([bool]$Condition, [string]$Name) {
    if ($Condition) { $script:passes++; Write-Host "PASS  $Name" }
    else { $script:failures++; Write-Host "FAIL  $Name" }
}

# Sorted, comma-joined property names of a parsed object, for comparing key sets.
function Get-KeySet($Object) {
    return ((@($Object.PSObject.Properties.Name) | Sort-Object) -join ',')
}

# Reads a golden file: the first line is isError=..., the body is the rest. A body that is not JSON (some goldens
# add a <<BLOCK>> note after the JSON) comes back as its raw text, which the helper must pass through unchanged.
function Read-Golden([string]$Path) {
    $lines = @(Get-Content -LiteralPath $Path -Encoding UTF8)
    $body = ($lines | Select-Object -Skip 1) -join "`n"
    try { return ConvertFrom-Json -InputObject $body -ErrorAction Stop }
    catch { return $body }
}

$goldenDir = Join-Path $PSScriptRoot '..\RoslynSentinel.Tests.Server\Resources\Golden\wire'
if (Test-Path -LiteralPath $goldenDir -PathType Container) {
    # Shaped error golden converts to the default golden's keys and error fields.
    $shapedMiss = Read-Golden (Join-Path $goldenDir 'Shape.A.ReadFile.miss.txt')
    $defaultMiss = Read-Golden (Join-Path $goldenDir 'A.ReadFile.miss.txt')
    $convMiss = ConvertFrom-WireShape $shapedMiss
    Assert-That ((Get-KeySet $convMiss) -ceq (Get-KeySet $defaultMiss)) 'golden: shaped error converts to the default top-level keys'
    Assert-That ([string]$convMiss.errorData.errorCode -ceq [string]$defaultMiss.errorData.errorCode) 'golden: shaped error errorData.errorCode matches the default golden'
    Assert-That ([string]$convMiss.errorData.message -ceq [string]$defaultMiss.errorData.message) 'golden: shaped error errorData.message matches the default golden'
    Assert-That ($null -eq $convMiss.PSObject.Properties['message']) 'golden: shaped error has no top-level message after conversion'

    # Shaped success golden converts to the default golden's keys.
    $shapedRange = Read-Golden (Join-Path $goldenDir 'Shape.A.ReadFile.range.txt')
    $defaultRange = Read-Golden (Join-Path $goldenDir 'A.ReadFile.range.txt')
    $convRange = ConvertFrom-WireShape $shapedRange
    Assert-That ((Get-KeySet $convRange) -ceq (Get-KeySet $defaultRange)) 'golden: shaped success converts to the default top-level keys'
    Assert-That ((Get-KeySet $convRange.successData) -ceq (Get-KeySet $defaultRange.successData)) 'golden: shaped success successData keys match the default golden'

    # Every non-Shape golden is already in the default shape and comes back as the same object.
    $nonShape = @(Get-ChildItem -LiteralPath $goldenDir -Filter '*.txt' | Where-Object { -not $_.Name.StartsWith('Shape.', [StringComparison]::Ordinal) })
    foreach ($file in $nonShape) {
        $body = Read-Golden $file.FullName
        $out = ConvertFrom-WireShape $body
        Assert-That ([object]::ReferenceEquals($body, $out)) "golden passthrough: $($file.Name) returned as the same object"
    }
}
else {
    Write-Host "SKIP  golden checks (no $goldenDir)"
}

# Omitted path mapping: comma list, leading whitespace kept, whole-key boundary, ordinal case-sensitive.
$pathBody = ConvertFrom-Json -InputObject '{"isError":false,"data":{"a":1},"largeResult":{"omitted":[{"path":"data.a,  message.b ,messageX,Data.a,detail"}]}}'
$pathOut = ConvertFrom-WireShape $pathBody
Assert-That ([string]$pathOut.largeResult.omitted[0].path -ceq 'successData.a,  errorData.message.b ,messageX,Data.a,errorData.detail') 'inline: omitted path comma list mapped entry by entry'

# Data becomes successData.
$dataBody = ConvertFrom-Json -InputObject '{"isError":false,"data":{"v":1}}'
$dataOut = ConvertFrom-WireShape $dataBody
Assert-That ($dataOut.successData.v -eq 1 -and $null -eq $dataOut.PSObject.Properties['data']) 'inline: data becomes successData'

# One-element omitted array stays an array.
$oneBody = ConvertFrom-Json -InputObject '{"isError":false,"data":{"a":1},"largeResult":{"omitted":[{"path":"data"}]}}'
$oneOut = ConvertFrom-WireShape $oneBody
Assert-That (($oneOut.largeResult.omitted -is [array]) -and ($oneOut.largeResult.omitted.Count -eq 1) -and ([string]$oneOut.largeResult.omitted[0].path -ceq 'successData')) 'inline: one-element omitted array stays an array'

# Empty omitted array stays empty.
$emptyBody = ConvertFrom-Json -InputObject '{"isError":false,"data":{"a":1},"largeResult":{"omitted":[]}}'
$emptyOut = ConvertFrom-WireShape $emptyBody
Assert-That (($emptyOut.largeResult.omitted -is [array]) -and ($emptyOut.largeResult.omitted.Count -eq 0)) 'inline: empty omitted array stays empty'

# Non-object inputs come back unchanged.
Assert-That ($null -eq (ConvertFrom-WireShape $null)) 'inline: null input returned unchanged'
Assert-That ((ConvertFrom-WireShape 'text') -ceq 'text') 'inline: string input returned unchanged'
Assert-That ((ConvertFrom-WireShape 42) -eq 42) 'inline: number input returned unchanged'
$arr = @(1, 2)
Assert-That ([object]::ReferenceEquals($arr, (ConvertFrom-WireShape $arr))) 'inline: array input returned as the same array'
$emptyArr = @()
Assert-That ([object]::ReferenceEquals($emptyArr, (ConvertFrom-WireShape $emptyArr))) 'inline: empty array input returned as the same array'
$hash = @{ isError = $true; message = 'x' }
Assert-That ([object]::ReferenceEquals($hash, (ConvertFrom-WireShape $hash))) 'inline: hashtable input returned unchanged'

# An isError body with successData and message is not shaped, so it comes back as the same object.
$notShaped = ConvertFrom-Json -InputObject '{"isError":true,"successData":{"a":1},"message":"m"}'
Assert-That ([object]::ReferenceEquals($notShaped, (ConvertFrom-WireShape $notShaped))) 'inline: isError body with successData and message is not shaped'

Write-Host "Passed $($script:passes), failed $($script:failures)"
if ($script:failures -gt 0) { exit 1 }
exit 0
