using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Core;

using static RoslynSentinel.Tests.Support.NotFoundTextAssert;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Services.Advanced;

// Not-found text of the SemanticRefactoringEngine lookups that moved onto the shared helpers (plan_not_found_error_orientation, Step 5e slice 2).
// WrapInUsingAsync (line-range form) is driven through WrapRange(wrapper: using), the tool that hosts it: a range holding no statement states the
// file's line count as the fact and offers GetFileOutline, and nothing is written (the file text is compared before and after).
// The engine-direct ConvertPropertyToMethodsAsync misses live in Tests.Engines.Basic.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class SemanticRefactoringMissAdvancedTests
{
    private const string InvoiceFile = "Invoice.cs";

    private const string InvoiceSource = """
        namespace Billing;

        public class Invoice
        {
            public int Number { get; set; }
            public string Customer { get; set; }

            public int Total()
            {
                var sum = 1;
                return sum;
            }
        }
        """;

    // ---- WrapRange(using, startLine, endLine): WrapInUsingAsync ----

    [Test]
    [Category("SemanticRefactoringEngine")]
    public async Task WrapRangeUsing_RangeWithNoStatements_StatesTheLineCountAndOffersTheOutlineAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((InvoiceFile, InvoiceSource));
        var before = workspace.ReadText(InvoiceFile);
        var tools = RoslynSentinel.Tests.Support.Advanced.TestServicesAdvanced.Create<RoslynSentinel.Services.Advanced.Refactoring.AdvancedRefactoringService>(workspace.Manager);

        // Lines 5-6 are two property declarations: no statement of a block body lies inside them.
        var result = await TestCall.Run(() => tools.WrapRangeTool(reason: "test message", filePath: workspace.PathOf(InvoiceFile), startLine: 5, endLine: 6, wrapper: WrapRangeWrapper.@using, name: "resource"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode.ToString(), Is.EqualTo(nameof(FailureCode.NotFound)), result.ErrorData.Message);
        var message = result.ErrorData.Message;
        Assert.That(message, Does.Contain("No statements were found in lines 5-6 of"));
        Assert.That(message, Does.Match(@"which has \d+ line\(s\)"));
        var outline = result.ErrorData.Facts.OfType<SourceOutlineHint>().Single();
        Assert.That(outline.Purpose, Is.EqualTo(SourceOutlinePurpose.LocateLines));
        Assert.That(outline.FilePath, Is.EqualTo(workspace.PathOf(InvoiceFile)));
        AssertFactsAndOptionsOnly(message);
        Assert.That(workspace.ReadText(InvoiceFile), Is.EqualTo(before), "A refused range must not write the file.");
    }

}
