using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Engines.Basic.SmallRefactors;
using RoslynSentinel.Engines.Core.NotFound;

#pragma warning disable CS8618
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.NotFound;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// The field-name miss of MsToolAugmentEngine.EncapsulateFieldSafeAsync (plan_not_found_error_orientation, Step 5e slice 4). Engine-direct:
/// no tool hosts EncapsulateFieldSafeAsync (Search references finds callers only in tests). A near field name gives the ranked retry, an
/// unrelated name gives the no-similar-name fact and a GetFileOutline option; the failed result carries the NotFound code and no new text.
/// </summary>
[TestFixture]
[Category("MsToolAugmentEngine")] // sentinel:auto-category
// Subject is the wording of the message: exempt from the long-message-pin ratchet (MessageTextRatchetTests).
[Category("MessageTextSubject")]
public class MsToolAugmentEncapsulateFieldMissTests
{
    private const string Source = """
        public class Counter
        {
            private int _count;
            public int Total;
        }
        """;

    private FakeWorkspaceManager _workspaceManager;
    private MsToolAugmentEngine _engine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Basic.TestEngines.MsToolAugmentEngine(_workspaceManager);
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Entity.cs", Source)]));
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private static void AssertFactsAndOptionsOnly(string message)
    {
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(message, Does.Not.Contain("not found."), "No bare 'not found.' sentence.");
    }

    private async Task<MsAugmentResult> RunMissAsync(string fieldName)
    {
        var result = await _engine.EncapsulateFieldSafeAsync("Entity.cs", fieldName);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.UpdatedContent, Is.Null, "nothing was generated or written");
        return result;
    }

    [Test]
    public async Task EncapsulateField_NearFieldName_OffersTheRankedRetryAsync()
    {
        var result = await RunMissAsync("Totl");
        var message = result.Error!;

        Assert.That(message, Does.Contain("Field 'Totl' was not found in 'Entity.cs'."));
        Assert.That(message, Does.Contain("Did you mean 'Total'?"));
        var retries = result.Facts.OfType<RetryTargetHint>().ToList();
        Assert.That(retries.Select(h => h.Selection.Name), Is.EqualTo(new[] { "Total" }));
        Assert.That(retries[0].FailedValue, Is.EqualTo("Totl"));
        Assert.That(retries[0].CorrectedValue, Is.EqualTo("Total"));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    public async Task EncapsulateField_NoSimilarFieldName_CarriesTheNoSimilarNameFactAsync()
    {
        var result = await RunMissAsync("Qzxvbnm");
        var message = result.Error!;

        Assert.That(message, Does.Contain("No field declared in 'Entity.cs' has a similar name to 'Qzxvbnm'."));
        var hints = result.Facts.OfType<DeclarationNotFoundHint>().ToList();
        Assert.That(hints.Select(h => h.Key), Is.EqualTo(new[] { DeclarationNotFoundHintKey.NoSimilarName }));
        Assert.That(hints[0].FilePath, Does.EndWith("Entity.cs"));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
    }
}
