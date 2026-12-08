# Idea: audit which mutating tools break callers and could fix them in the same edit

**Status:** NOT DESIGNED 2026-12-08. Owner idea of 2026-09-14, moved here from session memory; do not start unprompted.

## What happened
Centralizing about 40 `NormalizeWhitespace()` call sites took a manual snippet batch. A breaking edit
today is either rejected by the compile gate or followed by one edit per affected call site.

## The actual gap
Many call-site fixups are mechanically derivable, but only some tools apply them.

## Possible fixes (not decided)
- Inventory which tools already fix callers (`RenameSymbol` does; verify `ChangeSignature`) against
  `ModifyBaseType`, `MoveMember` and the proposed symbol-type change, then group by what a shared fixer
  could cover. Partly overtaken by `callSiteFixups`; check that first.

## Related
[proposal_redirect_calls_tool.md](../proposals/proposal_redirect_calls_tool.md).
