using System.Text.Json;

using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Basic.FileEdits;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class ExternalFileDriftResultWireTests
{
    [Test]
    public void LedgerEntries_KeepDerivedFields()
    {
        var result = new ExternalFileDriftResult
        {
            Operation = ExternalFileDriftOperation.LedgerList,
            LedgerEntries =
            [
                new CallSiteLedgerEntry
                {
                    EntryId = "entry-1",
                    FilePath = "Caller.cs",
                    Line = 3,
                    BrokenExpression = "local.Foo()",
                    OldStaticType = "ClassA",
                    Status = CallSiteStatus.Ambiguous,
                },
            ],
        };

        var wire = JsonSerializer.SerializeToElement(result, SentinelToolFactory.WireSerializerOptions);

        var entry = wire.GetProperty("ledgerEntries")[0];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(entry.GetProperty("brokenExpression").GetString(), Is.EqualTo("local.Foo()"));
            Assert.That(entry.GetProperty("status").GetString(), Is.EqualTo("Ambiguous"));
            Assert.That(wire.GetProperty("operation").GetString(), Is.EqualTo("LedgerList"));
            Assert.That(wire.TryGetProperty("facts", out _), Is.False);
        }
    }
}
