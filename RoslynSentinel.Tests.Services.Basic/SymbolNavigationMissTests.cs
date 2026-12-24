using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

// Not-found text of the SymbolNavigationEngine lookups that moved onto the shared helpers (plan_not_found_error_orientation, Step 5e slice 1).
// Each producer is driven through the tool that hosts it: a near-miss name gets the ranked "Did you mean" candidate with its retry, an
// unrelated name gets the no-similar-name fact and one orientation call, and a refused read writes nothing (none of these tools writes, so
// the file text is compared before and after).
// Producers covered: FindCallersAsync (file-pinned miss, solution-wide miss), FindImplementationsForMemberAsync (file-pinned miss,
// solution-wide miss), GetContainerMembersAsync (through Member view), GetTypeHierarchyAsync (through GetTypeInfo).
// Not covered: ReadMemberSourceAsync's defensive miss (resolved == null cannot occur once memberCandidates.Count > 0, so no tool reaches it).
// The call-graph and variable-lifetime producers live in Tests.Tools.Advanced (SymbolNavigationMissAdvancedTests) because their tools are Advanced.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class SymbolNavigationMissTests
{
    private const string FileName = "Calc.cs";

    private const string AlienName = "Zzzqqq";

    private const string Fixture = """
        namespace Billing.Orders;

        public class OrderPricingCalculator
        {
            public int ComputeTotal(int rate, int tax) => rate + tax;
        }

        public interface IPriced
        {
            int Price();
        }
        """;

    private static void AssertFactsAndOptionsOnly(string message)
    {
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(message, Does.Not.Contain("not found."), "No bare 'not found.' sentence.");
    }

    private static SymbolRelationshipService RelationshipTools(InMemoryWorkspace workspace)
    {
        return Support.Basic.TestTools.Create<SymbolRelationshipService>(workspace.Manager);
    }

    private static SymbolNavigationService NavigationTools(InMemoryWorkspace workspace)
    {
        var symbolNavigation = Support.Basic.TestTools.Create<SymbolNavigationEngine>(workspace.Manager);
        var impactAnalyzer = Support.Basic.TestTools.Create<ImpactAnalyzer>(workspace.Manager);
        return new SymbolNavigationService(symbolNavigation, impactAnalyzer, workspace.Manager, NullLogger<SymbolNavigationService>.Instance);
    }

    // Runs one refused call and returns its error text; the call must be a NotFound error and the file untouched.
    private static async Task<(string Message, IReadOnlyList<IEngineHint> Facts, string FilePath)> RunMissWithFactsAsync(Func<InMemoryWorkspace, Task<SentinelCallToolResult<object>>> call)
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var result = await call(workspace);
        Assert.That(result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound), result.ErrorData?.Message);
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused lookup must not write the file.");
        return (result.ErrorData?.Message ?? string.Empty, result.Facts, workspace.PathOf(FileName));
    }

    private static async Task<string> RunMissAsync(Func<InMemoryWorkspace, Task<SentinelCallToolResult<object>>> call) =>
        (await RunMissWithFactsAsync(call)).Message;

    // ---- FindReferences(callers): FindCallersAsync ----

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task FindReferencesCallers_FilePinnedMisspeltName_OffersTheNearNameAndSaysTheLookupNeverRanAsync()
    {
        var (message, facts, _) = await RunMissWithFactsAsync(w => TestCall.Run(() => RelationshipTools(w).FindReferences(reason: "test message", symbolName: "ComputeTotl", kind: FindReferencesKind.callers, filePath: w.PathOf(FileName), includeTests: false)));
        var retry = facts.OfType<RetryTargetHint>().Single(r => r.Selection.Name == "ComputeTotal");
        Assert.That(retry.FailedValue, Is.EqualTo("ComputeTotl"));
        Assert.That(retry.CorrectedValue, Is.EqualTo("ComputeTotal"));
        Assert.That(message, Does.Contain("not a zero-references result"));
        Assert.That(message, Does.Contain("Omitting filePath resolves symbolName by name across the solution."));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task FindReferencesCallers_FilePinnedNoSimilarName_StatesTheNoCandidateFactAsync()
    {
        var (message, facts, filePath) = await RunMissWithFactsAsync(w => TestCall.Run(() => RelationshipTools(w).FindReferences(reason: "test message", symbolName: AlienName, kind: FindReferencesKind.callers, filePath: w.PathOf(FileName), includeTests: false)));
        DeclarationNotFoundAssert.HasHint(facts, DeclarationNotFoundHintKey.NoSimilarName, filePath);
        Assert.That(message, Does.Not.Contain("Did you mean"));
        Assert.That(message, Does.Contain("not a zero-references result"));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task FindReferencesCallers_SolutionWideMisspeltName_RanksTheNearSymbolWithARetryTargetFactAsync()
    {
        var (message, facts, filePath) = await RunMissWithFactsAsync(w => TestCall.Run(() => RelationshipTools(w).FindReferences(reason: "test message", symbolName: "ComputeTotl", kind: FindReferencesKind.callers, includeTests: false)));
        Assert.That(message, Does.Contain("symbolName 'ComputeTotl' could not be resolved anywhere in the solution."));
        Assert.That(message, Does.Contain("not a zero-references result"));
        Assert.That(message, Does.Contain("ComputeTotal (method) in OrderPricingCalculator"));
        var retry = facts.OfType<RetryTargetHint>().Single(r => r.Selection.Name == "ComputeTotal");
        Assert.That(retry.Selection.ContainerName, Is.EqualTo("OrderPricingCalculator"));
        Assert.That(retry.Selection.FilePath, Is.EqualTo(filePath));
        Assert.That(retry.FailedValue, Is.Null, "A by-name miss repeats the call by selection, so no value is corrected.");
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task FindReferencesCallers_SolutionWideNoSimilarName_StatesTheNoCandidateFactWithNoRetryTargetAsync()
    {
        var (message, facts, _) = await RunMissWithFactsAsync(w => TestCall.Run(() => RelationshipTools(w).FindReferences(reason: "test message", symbolName: AlienName, kind: FindReferencesKind.callers, includeTests: false)));
        Assert.That(facts.OfType<RetryTargetHint>(), Is.Empty, "A whole-solution miss with no similar name has no candidate to retry.");
        Assert.That(message, Does.Contain("No symbol in the solution has a similar name."));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
    }

    // ---- FindReferences(implementations): FindImplementationsForMemberAsync ----

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task FindReferencesImplementations_FilePinnedMisspeltName_OffersTheNearNameOnceAsync()
    {
        var (message, facts, _) = await RunMissWithFactsAsync(w => TestCall.Run(() => RelationshipTools(w).FindReferences(reason: "test message", symbolName: "IPricd", kind: FindReferencesKind.implementations, filePath: w.PathOf(FileName), includeTests: false)));
        var retries = facts.OfType<RetryTargetHint>().Where(r => r.Selection.Name == "IPriced").ToList();
        Assert.That(retries, Has.Count.EqualTo(1), "The pinned-file candidates are given once, not repeated by the solution-wide text.");
        Assert.That(retries[0].FailedValue, Is.EqualTo("IPricd"));
        Assert.That(retries[0].CorrectedValue, Is.EqualTo("IPriced"));
        Assert.That(message, Does.Contain("not a zero-implementations result"));
        Assert.That(message, Does.Not.Contain("Did you mean one of these?"), "The solution-wide candidate list is not appended when the pinned file already named candidates.");
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task FindReferencesImplementations_FilePinnedNoSimilarName_StatesTheNoCandidateFactAsync()
    {
        var (message, facts, filePath) = await RunMissWithFactsAsync(w => TestCall.Run(() => RelationshipTools(w).FindReferences(reason: "test message", symbolName: AlienName, kind: FindReferencesKind.implementations, filePath: w.PathOf(FileName), includeTests: false)));
        DeclarationNotFoundAssert.HasHint(facts, DeclarationNotFoundHintKey.NoSimilarName, filePath);
        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task FindReferencesImplementations_SolutionWideMisspeltName_RanksTheNearSymbolWithARetryTargetFactAsync()
    {
        var (message, facts, _) = await RunMissWithFactsAsync(w => TestCall.Run(() => RelationshipTools(w).FindReferences(reason: "test message", symbolName: "IPricd", kind: FindReferencesKind.implementations, includeTests: false)));
        Assert.That(message, Does.Contain("symbolName 'IPricd' could not be resolved anywhere in the solution."));
        Assert.That(message, Does.Contain("not a zero-implementations result"));
        Assert.That(message, Does.Contain("IPriced (type)"));
        var retry = facts.OfType<RetryTargetHint>().Single(r => r.Selection.Name == "IPriced");
        Assert.That(retry.Selection.ContainerName, Is.Null, "A type candidate is retried by its name alone.");
        Assert.That(retry.Selection.FilePath, Does.EndWith(FileName));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task FindReferencesImplementations_SolutionWideNoSimilarName_StatesTheNoCandidateFactWithNoRetryTargetAsync()
    {
        var (message, facts, _) = await RunMissWithFactsAsync(w => TestCall.Run(() => RelationshipTools(w).FindReferences(reason: "test message", symbolName: AlienName, kind: FindReferencesKind.implementations, includeTests: false)));
        Assert.That(facts.OfType<RetryTargetHint>(), Is.Empty, "A whole-solution miss with no similar name has no candidate to retry.");
        Assert.That(message, Does.Contain("No symbol in the solution has a similar name."));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
    }

    // ---- Member(view): GetContainerMembersAsync ----

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task MemberView_MisspeltContainer_OffersTheNearContainerAndNamesWhatWasSearchedAsync()
    {
        var (message, facts, _) = await RunMissWithFactsAsync(w => TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(w.Manager).Member(reason: "test message", filePath: w.PathOf(FileName), operation: MemberAction.view, containerName: "OrderPricingCalculatr", autoStage: true)));
        var retry = facts.OfType<RetryTargetHint>().Single(r => r.Selection.Name == "OrderPricingCalculator");
        Assert.That(retry.FailedValue, Is.EqualTo("OrderPricingCalculatr"));
        Assert.That(retry.CorrectedValue, Is.EqualTo("OrderPricingCalculator"));
        Assert.That(message, Does.Contain("Searched: class, interface, struct, record and enum declarations"));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task MemberView_NoSimilarContainer_StatesTheNoCandidateFactAsync()
    {
        var (message, facts, filePath) = await RunMissWithFactsAsync(w =>TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(w.Manager).Member(reason: "test message", filePath: w.PathOf(FileName), operation: MemberAction.view, containerName: AlienName, autoStage: true)));
        DeclarationNotFoundAssert.HasHint(facts, DeclarationNotFoundHintKey.NoSimilarName, filePath);
        Assert.That(message, Does.Not.Contain("Did you mean"));
        Assert.That(message, Does.Contain("Searched: class, interface, struct, record and enum declarations"));
        AssertFactsAndOptionsOnly(message);
    }

    // ---- GetTypeInfo: GetTypeHierarchyAsync ----

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task GetTypeInfo_MisspeltType_RanksTheNearTypeWithARetryTargetFactAsync()
    {
        var (message, facts, filePath) = await RunMissWithFactsAsync(w => TestCall.Run(() => NavigationTools(w).GetTypeInfo(reason: "test message", typeName: "OrderPricingCalculatr", include: TypeInfoInclude.hierarchy)));
        Assert.That(message, Does.Contain("OrderPricingCalculator (type)"));
        var retry = facts.OfType<RetryTargetHint>().Single(r => r.Selection.Name == "OrderPricingCalculator");
        Assert.That(retry.Selection.ContainerName, Is.Null, "A type candidate is retried by its name alone.");
        Assert.That(retry.Selection.FilePath, Is.EqualTo(filePath));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task GetTypeInfo_NoSimilarType_StatesTheNoCandidateFactWithNoRetryTargetAsync()
    {
        var (message, facts, _) = await RunMissWithFactsAsync(w => TestCall.Run(() => NavigationTools(w).GetTypeInfo(reason: "test message", typeName: AlienName, include: TypeInfoInclude.hierarchy)));
        Assert.That(facts.OfType<RetryTargetHint>(), Is.Empty, "A whole-solution miss with no similar name has no candidate to retry.");
        Assert.That(message, Does.Contain("No symbol in the solution has a similar name."));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
    }

    // ---- InspectSymbol: file-lookup guard (plan_not_found_error_orientation, Step 5e) ----

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task InspectSymbol_MisspeltFile_ReturnsFileNearMatchAsync()
    {
        using var workspace = InMemoryWorkspace.Create((OrderPricingFixture.FileName, OrderPricingFixture.Source));
        var result = await TestCall.Run(() => NavigationTools(workspace).InspectSymbol(reason: "test message", filePath: "OrderPricingCalculater.cs", contextSnippet: "ComputeTotal", aspect: InspectSymbolAspect.info));
        Assert.That(result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(result.ErrorData?.ErrorCode.ToString(), Is.EqualTo(nameof(FailureCode.NotFound)), result.ErrorData?.Message);
        Assert.That(result.ErrorData?.Message, Does.Contain(OrderPricingFixture.FileName));
    }

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task InspectSymbol_SnippetNotInFile_ReportsTheFileOutlineFactAsync()
    {
        using var workspace = InMemoryWorkspace.Create((OrderPricingFixture.FileName, OrderPricingFixture.Source));
        var before = workspace.ReadText(OrderPricingFixture.FileName);
        var result = await TestCall.Run(() => NavigationTools(workspace).InspectSymbol(reason: "test message", filePath: OrderPricingFixture.FileName, contextSnippet: "NoSuchTextAnywhere", aspect: InspectSymbolAspect.info));
        Assert.That(result.IsError, Is.True, result.ErrorData?.Message);
        Assert.That(result.ErrorData?.ErrorCode.ToString(), Is.EqualTo(nameof(FailureCode.NotFound)), result.ErrorData?.Message);
        DeclarationNotFoundAssert.HasHint(result.Facts, DeclarationNotFoundHintKey.NoSimilarName, OrderPricingFixture.FileName);
        Assert.That(result.ErrorData?.Message ?? string.Empty, Does.Not.Contain("Re-check"));
        AssertFactsAndOptionsOnly(result.ErrorData?.Message ?? string.Empty);
        Assert.That(workspace.ReadText(OrderPricingFixture.FileName), Is.EqualTo(before), "A refused lookup must not write the file.");
    }

    // ---- FindReferences(callers) snippet miss: the retry fact names the declaration (T10) ----

    [Test]
    [Category("SymbolNavigationEngine")]
    public async Task SnippetMiss_ReportsRetryTargetWithDeclarationLine()
    {
        var (_, facts, filePath) = await RunMissWithFactsAsync(w => TestCall.Run(() => RelationshipTools(w).FindReferences(reason: "test message", symbolName: "ComputeTotal", kind: FindReferencesKind.callers, filePath: w.PathOf(FileName), contextSnippet: "no such text", includeTests: false)));
        var retry = facts.OfType<RetryTargetHint>().Single();
        Assert.That(retry.Selection.Name, Is.EqualTo("ComputeTotal"));
        Assert.That(retry.Selection.FilePath, Does.EndWith(FileName));
        Assert.That(retry.Selection.FilePath, Is.EqualTo(filePath));
        Assert.That(retry.Selection.ContextSnippet, Is.EqualTo("public int ComputeTotal(int rate, int tax) => rate + tax;"));
        Assert.That(retry.Selection.LineBefore, Is.Null, "The declaration line is unique in the file, so no line before is needed to pick it.");
    }
}
