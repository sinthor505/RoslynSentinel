# Issue: a large compile-gate rejection is just over the stock inline budget

**Status:** PARKED 2026-11-30. Owner: inline today under the offload thresholds; further cuts need an A/B model eval first.

## Symptom / question
Moved from TODO.md (2026-12-08), parked 2026-11-30.

- The offload thresholds are the budget times 1.25 (19,200 normal, 40,960 error-only,
  `LargeResultHelper.OffloadThresholdChars`), so the 16,374-char fixture is already inline in both cases.
- 049125c7: `DescribeAsync` lists each file once (`[n]` references) and `structuredDetail` `FilePath` values
  are solution-root-relative with the root carried once (`EditImpactDetail.SolutionRoot`).
- The 29-diagnostic fixture (`Tests/CompileGateRejectionSizeTests.cs`) went from about 21,000 to 16,374 chars,
  1,014 over `StockBudgetChars` 15360, so `Rejection_TwentyNineDiagnostics_FitsStockInlineBudget` is
  `[Explicit]` with a code TODO.
- Error-only rejections already use the `Whole` budget (40960), so the live gate does not cut it.

## Why it matters
Only if the smaller stock budget becomes the target. Cutting `sourceLine`/`spanText` or position fields may
change how well a model understands the rejection.

## Next step
Design the A/B eval, then decide the wire shape: drop `sourceLine`/`spanText` (about 5,500 chars repeated in
text and `structuredDetail`) or `startColumn`/`endLine`/`endColumn` (about 340 chars per 29). The explicit
size test could then target 19,200.
