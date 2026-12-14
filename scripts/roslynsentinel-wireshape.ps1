# Converts a single-data shaped tool response body back to the default envelope shape, so a script can read
# either. Mirrors RoslynSentinel.Common/Envelope/WireShapeConverter.cs and WirePaths.cs.
#
# Dot-source it. It defines $WireShapeKeys and functions only, and prints nothing. Safe under
# Set-StrictMode -Version Latest: members are read through PSObject.Properties, never by name.

$WireShapeKeys = @{
    IsError = 'isError'
    SuccessData = 'successData'
    ErrorData = 'errorData'
    OtherData = 'otherData'
    ErrorCode = 'errorCode'
    Message = 'message'
    LargeResult = 'largeResult'
    Data = 'data'
    Detail = 'detail'
    StructuredDetail = 'structuredDetail'
    Path = 'path'
    Omitted = 'omitted'
    Offloaded = 'offloaded'
}

# True when the parsed object is in the single-data shape (same rules as WireShapeConverter.IsShaped).
function Test-WireShaped($Root) {
    $props = $Root.PSObject.Properties
    $isError = $props[$WireShapeKeys.IsError]
    if ($null -eq $isError) { return $false }
    if ($null -ne $props[$WireShapeKeys.Data]) { return $true }
    return (($isError.Value -is [bool]) -and [bool]$isError.Value) -and
        ($null -ne $props[$WireShapeKeys.Message]) -and
        ($null -eq $props[$WireShapeKeys.SuccessData]) -and
        ($null -eq $props[$WireShapeKeys.ErrorData]) -and
        ($null -eq $props[$WireShapeKeys.Offloaded])
}

# Omitted-path mapping pairs: the wire key, then the default-shape key it maps to (WirePaths.SingleDataKeys).
function Get-WireOmittedPairs {
    return , @(
        @($WireShapeKeys.Data, $WireShapeKeys.SuccessData),
        @($WireShapeKeys.Message, ($WireShapeKeys.ErrorData + '.' + $WireShapeKeys.Message)),
        @($WireShapeKeys.Detail, ($WireShapeKeys.ErrorData + '.' + $WireShapeKeys.Detail)),
        @($WireShapeKeys.StructuredDetail, ($WireShapeKeys.ErrorData + '.' + $WireShapeKeys.StructuredDetail))
    )
}

# Maps one omitted path: each comma-separated entry keeps its leading whitespace, and its leading key is mapped
# only when that key is followed by the end, '.' or '['. Ordinal, case-sensitive.
function Convert-WireOmittedPath([string]$Path) {
    $pairs = Get-WireOmittedPairs
    $entries = $Path.Split(',')
    for ($i = 0; $i -lt $entries.Length; $i++) {
        $body = $entries[$i].TrimStart()
        $lead = $entries[$i].Substring(0, $entries[$i].Length - $body.Length)
        foreach ($pair in $pairs) {
            $from = [string]$pair[0]
            if (-not $body.StartsWith($from, [StringComparison]::Ordinal)) { continue }
            $next = if ($body.Length -eq $from.Length) { '' } else { [string]$body[$from.Length] }
            if ($next -eq '' -or $next -eq '.' -or $next -eq '[') {
                $entries[$i] = $lead + [string]$pair[1] + $body.Substring($from.Length)
                break
            }
        }
    }
    return ($entries -join ',')
}

# Copies one largeResult.omitted entry with its path mapped. Non-object entries and entries without a string path
# come back unchanged.
function Convert-WireOmittedEntry($Item) {
    if ($Item -isnot [System.Management.Automation.PSCustomObject]) { return $Item }
    $pathMember = $Item.PSObject.Properties[$WireShapeKeys.Path]
    if ($null -eq $pathMember -or $pathMember.Value -isnot [string]) { return $Item }
    $copy = [ordered]@{}
    foreach ($p in $Item.PSObject.Properties) { $copy[$p.Name] = $p.Value }
    $copy[$WireShapeKeys.Path] = Convert-WireOmittedPath $pathMember.Value
    return [pscustomobject]$copy
}

# Returns the default-shape object for a single-data shaped body. Any other input comes back unchanged. Never
# throws, and never mutates the input.
function ConvertFrom-WireShape {
    param($Response)

    if ($Response -isnot [System.Management.Automation.PSCustomObject]) {
        if ($Response -is [array]) { return , $Response }
        return $Response
    }

    try {
        if (-not (Test-WireShaped $Response)) { return $Response }

        $props = $Response.PSObject.Properties
        $hasMessage = $null -ne $props[$WireShapeKeys.Message]
        $errorKeys = @($WireShapeKeys.ErrorCode, $WireShapeKeys.Message, $WireShapeKeys.Detail, $WireShapeKeys.StructuredDetail, $WireShapeKeys.OtherData)

        $result = [ordered]@{}
        foreach ($p in $props) {
            if ($p.Name -ceq $WireShapeKeys.Data) { continue }
            if ($hasMessage -and ($errorKeys -ccontains $p.Name)) { continue }
            $result[$p.Name] = $p.Value
        }
        if ($null -ne $props[$WireShapeKeys.Data]) {
            $result[$WireShapeKeys.SuccessData] = $props[$WireShapeKeys.Data].Value
        }
        if ($hasMessage) {
            $errorData = [ordered]@{}
            foreach ($key in $errorKeys) {
                $member = $props[$key]
                if ($null -ne $member) { $errorData[$key] = $member.Value }
            }
            $result[$WireShapeKeys.ErrorData] = [pscustomobject]$errorData
        }

        $largeResult = $props[$WireShapeKeys.LargeResult]
        if ($null -ne $largeResult -and $largeResult.Value -is [System.Management.Automation.PSCustomObject]) {
            $lrProps = $largeResult.Value.PSObject.Properties
            $newLargeResult = [ordered]@{}
            foreach ($lp in $lrProps) { $newLargeResult[$lp.Name] = $lp.Value }
            $omitted = $lrProps[$WireShapeKeys.Omitted]
            if ($null -ne $omitted -and $omitted.Value -is [array]) {
                $mapped = [System.Collections.Generic.List[object]]::new()
                foreach ($item in $omitted.Value) { $mapped.Add((Convert-WireOmittedEntry $item)) }
                $newLargeResult[$WireShapeKeys.Omitted] = $mapped.ToArray()
            }
            $result[$WireShapeKeys.LargeResult] = [pscustomobject]$newLargeResult
        }

        return [pscustomobject]$result
    }
    catch {
        return $Response
    }
}
