using RoslynSentinel.Common.OperationLedger;

namespace RoslynSentinel.Tests.Fakes;

// Test stub: supplies a fresh edit attribution ledger per test.
public sealed class StubEditAttributionLedgerProvider : IEditAttributionLedgerProvider
{
    public EditAttributionLedger EditAttributions { get; } = new();
}
