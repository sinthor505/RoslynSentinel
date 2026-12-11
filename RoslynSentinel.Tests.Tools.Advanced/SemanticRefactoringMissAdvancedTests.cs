using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;

namespace RoslynSentinel.Tests.Tools.Advanced;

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

    private static void AssertFactsAndOptionsOnly(string message)
    {
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(message, Does.Not.Contain("not found."), "No bare 'not found.' sentence.");
        Assert.That(message, Does.Not.Contain("Choose a range"), "No instruction sentence.");
    }

    // ---- WrapRange(using, startLine, endLine): WrapInUsingAsync ----

    [Test]
    [Category("SemanticRefactoringEngine")]
    public async Task WrapRangeUsing_RangeWithNoStatements_StatesTheLineCountAndOffersTheOutlineAndWritesNothingAsync()
    {
        using var workspace = InMemoryWorkspace.Create((InvoiceFile, InvoiceSource));
        var before = workspace.ReadText(InvoiceFile);
        var tools = BatteryToolFactory.CreateAdvancedRefactoringTools(workspace.Manager);

        // Lines 5-6 are two property declarations: no statement of a block body lies inside them.
        var result = await tools.WrapRangeTool(reason: "test message", workspace.PathOf(InvoiceFile), 5, 6, WrapRangeWrapper.@using, "resource");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode.ToString(), Is.EqualTo(nameof(ToolErrorCode.NotFound)), result.ErrorData.Message);
        var message = result.ErrorData.Message;
        Assert.That(message, Does.Contain("No statements were found in lines 5-6 of"));
        Assert.That(message, Does.Match(@"which has \d+ line\(s\)"));
        Assert.That(message, Does.Contain("GetFileOutline"));
        AssertFactsAndOptionsOnly(message);
        Assert.That(workspace.ReadText(InvoiceFile), Is.EqualTo(before), "A refused range must not write the file.");
    }

}
