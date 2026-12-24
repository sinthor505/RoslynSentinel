using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Consumer-path proof for the shared docCommentId not-found path (SymbolWireResolver, behind
/// ISymbolResolver.ResolveFromWireAsync): each test calls the real tool entry point (RenameSymbol, DeleteUnusedSymbol,
/// PreviewRenameImpact), never the resolver or the text builder directly. A misspelt id gets the ranked candidate with
/// file, container and a prefilled call; an id nothing resembles gets the no-similar-name text with one orientation call
/// and the report-it-does-not-exist sentence; a method id without a parameter list resolves to the only method of that
/// name, or lists the overloads as an invalid-argument error. Project names contain no "Test".
/// </summary>
[TestFixture]
[Category("RefactoringSignatureTools")]
// Subject is the wording of the message: exempt from the long-message-pin ratchet (MessageTextRatchetTests).
[Category("MessageTextSubject")]
// ToolCallHint.Current is a process-wide static: the tests Install() a catalog, so they must not run in parallel.
[NonParallelizable]
public class DocCommentIdNotFoundCandidateTests
{
    private const string ProjectName = "OrderApp";

    private const string OverloadSource = """
        namespace Fixture;

        public class Overloaded
        {
            public int Get(int a) => a;

            public int Get(string s) => s.Length;
        }
        """;

    // A real PersistentWorkspaceManager over the in-memory fixture solution: not-found paths never write, so no files are needed.
    private static FakeWorkspaceManager NewManager()
    {
        var manager = FakeWorkspaceManager.ReadWrite();
        manager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject(ProjectName, [
            (OrderPricingFixture.FileName, OrderPricingFixture.Source),
        ]));
        return manager;
    }

    // CalcDisc's exact id in the OrderPricingFixture; the misspelt ids below (CalcDsc) must lead here.
    private const string CorrectedCalcDiscId = "M:Fixture.OrderPricingCalculator.CalcDisc(System.Decimal,System.Decimal)";

    private static async Task<SentinelCallToolResult<object>> RenameAsync(string docCommentId)
    {
        using var manager = NewManager();
        var tools = TestTools.RefactoringSignatureService(manager);
        return await TestCall.Run(() => tools.RenameSymbol(reason: "test message", projectName: ProjectName, docCommentId: docCommentId, newName: "Whatever", dryRun: true));
    }

    private static async Task<SentinelCallToolResult<object>> PreviewAsync(string docCommentId)
    {
        using var manager = NewManager();
        var tools = TestTools.Create<SymbolRelationshipService>(manager);
        return await TestCall.Run(() => tools.PreviewRenameImpact(reason: "test message", docCommentId: docCommentId, projectName: ProjectName));
    }

    [Test]
    public async Task RenameSymbol_MisspeltMethodId_NamesCandidateWithItsIdAndTheCorrectedRenameCall()
    {
        using var _ = SearchHintCatalogFixture.Install();
        const string misspelt = "M:Fixture.OrderPricingCalculator.CalcDsc(System.Decimal,System.Decimal)";
        var result = await RenameAsync(misspelt);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData?.Message;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("CalcDisc"), "the similar declared method is named");
            Assert.That(message, Does.Contain(OrderPricingFixture.FileName), "the candidate's declaring file is named");
            Assert.That(message, Does.Contain("OrderPricingCalculator"), "the candidate's container is named");
            Assert.That(message, Does.Contain($"docCommentId '{CorrectedCalcDiscId}'"), "the candidate's exact id is stated as a fact");
            Assert.That(result.ErrorData!.Facts.OfType<RoslynSentinel.Common.NotFound.RetryTargetHint>().Select(hint => (hint.Selection.Name, hint.FailedValue, hint.CorrectedValue)),
                Does.Contain(("CalcDisc", misspelt, CorrectedCalcDiscId)), "the retry fact repeats the caller's own call with the id corrected");
            Assert.That(ToolCallHint.Call("Search", ("mode", "symbol")), Does.StartWith("Search("), "the fixture catalog renders a Search call, so the absence below is meaningful");
            Assert.That(message, Does.Not.Contain("Search("), "the per-candidate Search call is replaced");
            Assert.That(message, Does.Not.Contain("CalcDsc(System.Decimal"), "the corrected call does not repeat the misspelt id");
            Assert.That(message, Does.Contain($"project '{ProjectName}'"), "the scope names the project searched");
            Assert.That(message, Does.Not.Contain("no longer resolves"));
        }
    }

    [Test]
    public async Task RenameSymbol_MethodIdNothingResembles_SaysNoSimilarNameOrientsWithFileOutlineAndOffersToReport()
    {
        var result = await RenameAsync("M:Fixture.OrderPricingCalculator.ApplyLoyaltyBonus(System.Decimal)");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData?.Message;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("ApplyLoyaltyBonus"));
            Assert.That(message, Does.Contain("No symbol in the solution has a similar name"));
            Assert.That(result.ErrorData!.Facts.OfType<RoslynSentinel.Common.NotFound.DeclarationNotFoundHint>().Select(hint => (hint.Key, System.IO.Path.GetFileName(hint.FilePath))),
                Does.Contain((RoslynSentinel.Common.NotFound.DeclarationNotFoundHintKey.NoSimilarName, OrderPricingFixture.FileName)), "the container resolves, so its file is the orientation fact");
            Assert.That(result.ErrorData!.Facts.OfType<RoslynSentinel.Common.NotFound.RetryTargetHint>(), Is.Empty, "no candidate, so no retry");
            Assert.That(message, Does.Not.Contain("tell the user"));
            Assert.That(message, Does.Not.Contain("no longer resolves"));
        }
    }

    [Test]
    public async Task PreviewRenameImpact_MisspeltMethodId_NamesCandidateWithItsIdAndTheCorrectedPreviewCall()
    {
        using var _ = SearchHintCatalogFixture.Install();
        const string misspelt = "M:Fixture.OrderPricingCalculator.CalcDsc(System.Decimal,System.Decimal)";
        var result = await PreviewAsync(misspelt);

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound), result.ErrorData?.Message);
        var message = result.ErrorData?.Message;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("CalcDisc"));
            Assert.That(message, Does.Contain($"docCommentId '{CorrectedCalcDiscId}'"), "the candidate's exact id is stated as a fact");
            Assert.That(result.ErrorData!.Facts.OfType<RoslynSentinel.Common.NotFound.RetryTargetHint>().Select(hint => (hint.Selection.Name, hint.FailedValue, hint.CorrectedValue)),
                Does.Contain(("CalcDisc", misspelt, CorrectedCalcDiscId)), "the retry fact repeats the caller's own call with the id corrected");
            Assert.That(ToolCallHint.Call("Search", ("mode", "symbol")), Does.StartWith("Search("), "the fixture catalog renders a Search call, so the absence below is meaningful");
            Assert.That(message, Does.Not.Contain("Search("), "the per-candidate Search call is replaced");
            Assert.That(message, Does.Not.Contain("no longer resolves"));
        }
    }

    [Test]
    public async Task DeleteUnusedSymbol_MethodIdWithoutParameterList_UniqueMethod_ResolvesAndDeletesIt()
    {
        // FakeWorkspaceManager.Symbols runs the same SymbolWireResolver as the real manager.
        using var workspace = InMemoryWorkspace.Create((OrderPricingFixture.FileName, OrderPricingFixture.Source));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.CoreRefactoring.DeleteUnusedSymbol(reason: "test message", filePath: workspace.PathOf(OrderPricingFixture.FileName),
            projectName: "InMemoryProject", docCommentId: "M:Fixture.OrderPricingCalculator.CalcDisc"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var text = workspace.ReadText(OrderPricingFixture.FileName);
        Assert.That(text, Does.Not.Contain("CalcDisc"), "the only method of that name was resolved and deleted");
        Assert.That(text, Does.Contain("OrderCheckout"), "the other methods are untouched");
    }

    [Test]
    public async Task DeleteUnusedSymbol_MethodIdWithoutParameterList_TwoOverloads_ErrorsInvalidArgumentAndListsBothIdsWithoutWriting()
    {
        using var workspace = InMemoryWorkspace.Create(("Overloaded.cs", OverloadSource));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.CoreRefactoring.DeleteUnusedSymbol(reason: "test message", filePath: workspace.PathOf("Overloaded.cs"),
            projectName: "InMemoryProject", docCommentId: "M:Fixture.Overloaded.Get"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument), result.ErrorData.Message);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData.Message, Does.Contain("missing its parameter list"));
            Assert.That(result.ErrorData.Message, Does.Contain("M:Fixture.Overloaded.Get(System.Int32)"));
            Assert.That(result.ErrorData.Message, Does.Contain("M:Fixture.Overloaded.Get(System.String)"));
            Assert.That(result.ErrorData.Message, Does.Contain("the one you mean"));
            Assert.That(workspace.ReadText("Overloaded.cs"), Does.Contain("public int Get(string s)"), "nothing was deleted");
        }
    }

    [Test]
    public async Task DeleteUnusedSymbol_MisspeltMethodId_NamesCandidateAndDeletesNothing()
    {
        using var _ = SearchHintCatalogFixture.Install();
        const string misspelt = "M:Fixture.OrderPricingCalculator.CalcDsc(System.Decimal,System.Decimal)";
        using var workspace = InMemoryWorkspace.Create((OrderPricingFixture.FileName, OrderPricingFixture.Source));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.CoreRefactoring.DeleteUnusedSymbol(reason: "test message", filePath: workspace.PathOf(OrderPricingFixture.FileName),
            projectName: "InMemoryProject", docCommentId: misspelt));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound), result.ErrorData.Message);
        Assert.That(result.ErrorData.Message, Does.Contain("CalcDisc"));
        Assert.That(workspace.ReadText(OrderPricingFixture.FileName), Does.Contain("CalcDisc"));
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData.Message, Does.Contain($"docCommentId '{CorrectedCalcDiscId}'"), "the candidate's exact id is stated as a fact");
            Assert.That(result.ErrorData.Facts.OfType<RoslynSentinel.Common.NotFound.RetryTargetHint>().Select(hint => (hint.Selection.Name, hint.FailedValue, hint.CorrectedValue)),
                Does.Contain(("CalcDisc", misspelt, CorrectedCalcDiscId)), "the retry fact repeats the caller's own call with the id corrected");
            Assert.That(ToolCallHint.Call("Search", ("mode", "symbol")), Does.StartWith("Search("), "the fixture catalog renders a Search call, so the absence below is meaningful");
            Assert.That(result.ErrorData.Message, Does.Not.Contain("Search("), "the per-candidate Search call is replaced");
        }
    }

    [Test]
    public async Task DeleteUnusedSymbol_MethodIdNothingResembles_SaysNoSimilarNameWithoutIdFactOrRetryCall()
    {
        using var workspace = InMemoryWorkspace.Create((OrderPricingFixture.FileName, OrderPricingFixture.Source));
        var tools = RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager);

        var result = await TestCall.Run(() => tools.CoreRefactoring.DeleteUnusedSymbol(reason: "test message", filePath: workspace.PathOf(OrderPricingFixture.FileName),
            projectName: "InMemoryProject", docCommentId: "M:Fixture.OrderPricingCalculator.ApplyLoyaltyBonus(System.Decimal)"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound), result.ErrorData.Message);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(result.ErrorData.Message, Does.Contain("No symbol in the solution has a similar name"));
            Assert.That(result.ErrorData.Facts.OfType<RoslynSentinel.Common.NotFound.DeclarationNotFoundHint>().Select(hint => (hint.Key, System.IO.Path.GetFileName(hint.FilePath))),
                Does.Contain((RoslynSentinel.Common.NotFound.DeclarationNotFoundHintKey.NoSimilarName, OrderPricingFixture.FileName)), "the container resolves, so its file is the orientation fact");
            Assert.That(result.ErrorData.Facts.OfType<RoslynSentinel.Common.NotFound.RetryTargetHint>(), Is.Empty, "no candidate, so no retry");
            Assert.That(result.ErrorData.Message, Does.Not.Contain("docCommentId '"), "no candidate, so no id fact");
            Assert.That(result.ErrorData.Message, Does.Not.Contain("DeleteUnusedSymbol("), "no candidate, so no retry call");
            Assert.That(workspace.ReadText(OrderPricingFixture.FileName), Does.Contain("CalcDisc"));
        }
    }

    [Test]
    public async Task PreviewRenameImpact_MethodIdNothingResembles_SaysNoSimilarNameWithoutIdFactOrRetryCall()
    {
        var result = await PreviewAsync("M:Fixture.OrderPricingCalculator.ApplyLoyaltyBonus(System.Decimal)");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound), result.ErrorData?.Message);
        var message = result.ErrorData?.Message;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(message, Does.Contain("No symbol in the solution has a similar name"));
            Assert.That(result.ErrorData!.Facts.OfType<RoslynSentinel.Common.NotFound.DeclarationNotFoundHint>().Select(hint => (hint.Key, System.IO.Path.GetFileName(hint.FilePath))),
                Does.Contain((RoslynSentinel.Common.NotFound.DeclarationNotFoundHintKey.NoSimilarName, OrderPricingFixture.FileName)), "the container resolves, so its file is the orientation fact");
            Assert.That(result.ErrorData!.Facts.OfType<RoslynSentinel.Common.NotFound.RetryTargetHint>(), Is.Empty, "no candidate, so no retry");
            Assert.That(message, Does.Not.Contain("docCommentId '"), "no candidate, so no id fact");
            Assert.That(message, Does.Not.Contain("PreviewRenameImpact("), "no candidate, so no retry call");
        }
    }
}
