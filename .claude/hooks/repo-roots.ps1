# Which folders count as this repo: the main checkout and its sibling worktrees named <main>-wt-<slug>.
# Not every git worktree: the MCP tools only see the loaded solution, so other trees stay outside.
# Dot-sourced by enforce-dogfood.ps1 and enforce-dto-justification.ps1 after they set $repoRoot.

# A hook copy running inside a worktree still knows main.
$mainRoot = $repoRoot -replace '-wt-[^\\/]+$', ''

# The checkout root that $full (an absolute, normalized path) is in, else $null.
function Get-CheckoutRoot([string]$full) {
    $pattern = '^' + [regex]::Escape($mainRoot) + '(-wt-[^\\/]+)?(?=$|[\\/])'
    $m = [regex]::Match($full, $pattern, [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
    if ($m.Success) { return $m.Value }
    return $null
}

function Test-InRepoPath([string]$full) { return [bool](Get-CheckoutRoot $full) }
