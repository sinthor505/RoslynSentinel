using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Core.Data;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Tool-level coverage for the <c>Search</c> tool's modes: the blank-query rejection, the
/// InvalidArgument rejection of parameters that do not apply to a mode, the callers and
/// implementations modes, and the syntax-only attribute mode (including includeTests).
/// </summary>
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("WorkspaceTools")]
public class SearchModeTests
{
    private const string ProbeFile = "ContosoOrders.Core/SearchModeProbe.cs";

    private const string ProbeSource =
        "namespace ContosoOrders.Core;" + "\n" +
        "public interface ISearchModeProbe" + "\n" +
        "{" + "\n" +
        "    void Target();" + "\n" +
        "}" + "\n" +
        "public class SearchModeProbeImpl : ISearchModeProbe" + "\n" +
        "{" + "\n" +
        "    public void Target() { }" + "\n" +
        "}" + "\n" +
        "public class SearchModeProbeCaller" + "\n" +
        "{" + "\n" +
        "    public void Invoke(ISearchModeProbe probe) { probe.Target(); }" + "\n" +
        "}" + "\n" +
        "public sealed class ProbeMarkerAttribute : System.Attribute { }" + "\n" +
        "[ProbeMarker]" + "\n" +
        "public class MarkedProbe { }" + "\n" +
        "public sealed class CoFooAttribute : System.Attribute { }" + "\n" +
        "public sealed class CoBarAttribute : System.Attribute { }" + "\n" +
        "[CoFoo]" + "\n" +
        "[CoBar]" + "\n" +
        "public class CoBothMarked { }" + "\n" +
        "[CoFoo]" + "\n" +
        "public class CoFooOnly { }" + "\n";

    // Lives in a test project of the sample solution; must be excluded when includeTests is false.
    private const string TestProjectFile = "ContosoOrders.Tests/SearchModeTestProjectUsage.cs";

    private const string TestProjectSource =
        "namespace ContosoOrders.Tests;" + "\n" +
        "[ProbeMarker]" + "\n" +
        "public class TestMarkedProbe { }" + "\n" +
        "public sealed class TestOnlyMarkerAttribute : System.Attribute { }" + "\n" +
        "[TestOnlyMarker]" + "\n" +
        "public class TestOnlyUsage { }" + "\n";

    private sealed record Harness(ContosoOrdersInMemory Solution, WorkspaceServiceSet Tools) : IDisposable
    {
        public IWorkspaceManager Workspace => Solution.Manager;

        public void Dispose() => Solution.Dispose();
    }

    /// <summary>An in-memory ContosoOrders-shaped solution holding the two probe files.</summary>
    private static Task<Harness> CreateHarnessAsync()
    {
        var solution = ContosoOrdersInMemory.Create(
            [(Path.GetFileName(ProbeFile), ProbeSource)],
            [(Path.GetFileName(TestProjectFile), TestProjectSource)]);

        return Task.FromResult(new Harness(solution, RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(solution.Manager)));
    }

    private static string ProbeFilePath(Harness h) => h.Solution.PathOf(ProbeFile);

    // Positive control for "excluded" and "accepted" asserts: the declaration really is in the solution being searched.
    private static async Task AssertSearchFindsAsync(Harness h, SearchMode mode, string query, string expected, bool exactMatch = true)
    {
        var control = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search positive control for a negative assert",
            mode: mode,
            query: query,
            exactMatch: exactMatch, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(control.IsError, Is.Not.True, control.ErrorData?.Message);
        Assert.That(Serialize(control.SuccessData), Does.Contain(expected),
            $"Positive control: {mode} search for '{query}' must report '{expected}'.");
    }

    private static string Serialize(object? value) => System.Text.Json.JsonSerializer.Serialize(value);

    [Test]
    public async Task Search_CallersMode_WithoutQuery_IsInvalidArgumentError()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search mode query required regression",
            mode: SearchMode.callers, query: null, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.True, "A blank query must be rejected for mode callers.");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData!.Facts, Is.Empty, "a missing query names the missing value and offers no example call");
    }

    [Test]
    public async Task Search_TextMode_WithIrrelevantParameter_IsInvalidArgumentError()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search irrelevant parameter rejection regression",
            mode: SearchMode.text,
            query: "Target",
            symbolKind: SymbolKindFilter.method, fileGlob: null, maxResults: 200, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.True, "A symbol-only parameter passed to mode text must be rejected.");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("ignores"));
        Assert.That(result.ErrorData?.Message, Does.Contain("symbolKind"));
    }

    [Test]
    public async Task Search_TextMode_ContextLines2_ReturnsTwoLinesBeforeAndAfterEachHit()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search text context lines two-before-and-after regression",
            mode: SearchMode.text,
            query: "public class MarkedProbe",
            contextLines: 2, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        var hit = ((TextSearchResult)result.SuccessData!).Matches
            .Single(m => m.Preview.Contains("public class MarkedProbe"));
        Assert.That(hit.ContextBefore, Is.EqualTo(new[]
        {
            "public sealed class ProbeMarkerAttribute : System.Attribute { }",
            "[ProbeMarker]",
        }), "contextLines 2 must return the two source lines above the hit.");
        Assert.That(hit.ContextAfter, Is.EqualTo(new[]
        {
            "public sealed class CoFooAttribute : System.Attribute { }",
            "public sealed class CoBarAttribute : System.Attribute { }",
        }), "contextLines 2 must return the two source lines below the hit.");
    }

    [Test]
    public async Task Search_TextMode_ContextLinesOmitted_ReturnsNullContext()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search text context lines omitted regression",
            mode: SearchMode.text,
            query: "public class MarkedProbe", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        var hit = ((TextSearchResult)result.SuccessData!).Matches
            .Single(m => m.Preview.Contains("public class MarkedProbe"));
        Assert.That(hit.ContextBefore, Is.Null, "Without contextLines the match must carry no ContextBefore.");
        Assert.That(hit.ContextAfter, Is.Null, "Without contextLines the match must carry no ContextAfter.");
    }

    [Test]
    public async Task Search_TextMode_ContextLinesAboveMax_IsClampedToTen()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search text context lines clamp to ten regression",
            mode: SearchMode.text,
            query: "probe.Target",
            contextLines: 50, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        var hit = ((TextSearchResult)result.SuccessData!).Matches
            .Single(m => m.Preview.Contains("probe.Target"));
        Assert.That(hit.ContextBefore, Has.Count.EqualTo(10), "contextLines above 10 must be clamped to 10 before the hit.");
        Assert.That(hit.ContextAfter, Has.Count.EqualTo(10), "contextLines above 10 must be clamped to 10 after the hit.");
    }

    [Test]
    public async Task Search_SymbolMode_WithContextLines_IsInvalidArgumentError()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search symbol contextLines rejection regression",
            mode: SearchMode.symbol,
            query: "SearchModeProbeImpl",
            contextLines: 2, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, ct: default));

        Assert.That(result.IsError, Is.True, "A text-only parameter passed to mode symbol must be rejected.");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("ignores"));
        Assert.That(result.ErrorData?.Message, Does.Contain("contextLines"));
    }

    [Test]
    public async Task Search_CallersMode_FindsCallerOfInterfaceMethod()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search callers mode regression",
            mode: SearchMode.callers,
            query: "Target",
            filePath: ProbeFilePath(h),
            contextSnippet: "void Target();", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        Assert.That(Serialize(result.SuccessData), Does.Contain("Invoke"),
            "Callers of ISearchModeProbe.Target must include SearchModeProbeCaller.Invoke.");
    }

    [Test]
    public async Task Search_ImplementationsMode_FindsImplementerOfInterfaceMethod()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search implementations mode regression",
            mode: SearchMode.implementations,
            query: "Target",
            filePath: ProbeFilePath(h),
            contextSnippet: "void Target();", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        Assert.That(Serialize(result.SuccessData), Does.Contain("SearchModeProbeImpl"),
            "Implementations of ISearchModeProbe.Target must include SearchModeProbeImpl.Target.");
    }

    [Test]
    public async Task Search_CallersMode_SnippetStartsAtReturnType_ResolvesEnclosingMethod()
    {
        // A snippet beginning at a return-type keyword must resolve the enclosing method, not System.Void.
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search callers snippet return type regression",
            mode: SearchMode.callers,
            query: "Target",
            filePath: ProbeFilePath(h),
            contextSnippet: "void Target();", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        var json = Serialize(result.SuccessData);
        Assert.That(json, Does.Contain("Invoke"),
            "The snippet 'void Target();' must resolve ISearchModeProbe.Target, so its real caller SearchModeProbeCaller.Invoke is reported.");
        Assert.That(json, Does.Not.Contain("System.Void"),
            "A return-type keyword snippet must not resolve to System.Void.");
    }

    [Test]
    public async Task Search_CallersMode_SnippetNameMismatch_ReturnsNotFoundNotSystemVoid()
    {
        // The snippet resolves to Invoke, which does not match the query Target: must be NotFound, not a wrong symbol.
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search callers snippet name mismatch regression",
            mode: SearchMode.callers,
            query: "Target",
            filePath: ProbeFilePath(h),
            contextSnippet: "public void Invoke(ISearchModeProbe probe) { probe.Target(); }", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.True, "A snippet resolving to a differently named symbol must return an error.");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));

        // Control: the same file and snippet do resolve when the query matches, so NotFound is the name mismatch.
        var control = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search callers snippet name match control",
            mode: SearchMode.callers,
            query: "Invoke",
            filePath: ProbeFilePath(h),
            contextSnippet: "public void Invoke(ISearchModeProbe probe) { probe.Target(); }", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(control.IsError, Is.Not.True, control.ErrorData?.Message);
    }

    [Test]
    public async Task Search_AttributeMode_FindsDecoratedType()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search attribute mode regression",
            mode: SearchMode.attribute,
            query: "ProbeMarker", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        Assert.That(Serialize(result.SuccessData), Does.Contain("MarkedProbe"));
    }

    [Test]
    public async Task Search_AttributeMode_IncludeTestsFalse_ExcludesTestProjectOccurrence()
    {
        using var h = await CreateHarnessAsync();

        var withoutTests = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search attribute excludes test projects regression",
            mode: SearchMode.attribute,
            query: "ProbeMarker",
            includeTests: false, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(withoutTests.IsError, Is.Not.True, withoutTests.ErrorData?.Message);
        var withoutTestsJson = Serialize(withoutTests.SuccessData);
        Assert.That(withoutTestsJson, Does.Contain("MarkedProbe"));
        Assert.That(withoutTestsJson, Does.Not.Contain("TestMarkedProbe"),
            "includeTests=false must skip the occurrence in the test project.");

        var withTests = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search attribute includes test projects regression",
            mode: SearchMode.attribute,
            query: "ProbeMarker",
            includeTests: true, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(withTests.IsError, Is.Not.True, withTests.ErrorData?.Message);
        Assert.That(Serialize(withTests.SuccessData), Does.Contain("TestMarkedProbe"),
            "includeTests=true must include the occurrence in the test project.");
    }

    [Test]
    public async Task Search_AttributeMode_HasAttribute_KeepsOnlyOwnersCarryingBothAttributes()
    {
        using var h = await CreateHarnessAsync();
        await AssertSearchFindsAsync(h, SearchMode.attribute, "CoFoo", "CoFooOnly");

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search attribute hasAttribute co-attribute filter regression",
            mode: SearchMode.attribute,
            query: "CoFoo",
            hasAttribute: "CoBar", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        var json = Serialize(result.SuccessData);
        Assert.That(json, Does.Contain("CoBothMarked"), "The class carrying both CoFoo and CoBar must be reported.");
        Assert.That(json, Does.Not.Contain("CoFooOnly"), "A class carrying only CoFoo must be excluded by hasAttribute CoBar.");
    }

    [TestCase("CoBar")]
    [TestCase("CoBarAttribute")]
    [TestCase("ContosoOrders.Core.CoBar")]
    [TestCase("ContosoOrders.Core.CoBarAttribute")]
    public async Task Search_AttributeMode_HasAttribute_MatchesSpellingVariants(string hasAttribute)
    {
        using var h = await CreateHarnessAsync();
        await AssertSearchFindsAsync(h, SearchMode.attribute, "CoFoo", "CoFooOnly");

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search attribute hasAttribute spelling variants regression",
            mode: SearchMode.attribute,
            query: "CoFoo",
            hasAttribute: hasAttribute, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        var json = Serialize(result.SuccessData);
        Assert.That(json, Does.Contain("CoBothMarked"), $"hasAttribute '{hasAttribute}' must match CoBar, with or without the Attribute suffix or namespace.");
        Assert.That(json, Does.Not.Contain("CoFooOnly"));
    }

    [Test]
    public async Task Search_AttributeMode_HasAttributeNoMatch_ReturnsEmptySuccessAndSkipsBroadening()
    {
        using var h = await CreateHarnessAsync();
        await AssertSearchFindsAsync(h, SearchMode.attribute, "CoFoo", "CoBothMarked");
        await AssertSearchFindsAsync(h, SearchMode.attribute, "CoFoo", "CoFooOnly");

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search attribute hasAttribute no match regression",
            mode: SearchMode.attribute,
            query: "CoFoo",
            hasAttribute: "NoSuchCoAttribute", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        var json = Serialize(result.SuccessData);
        Assert.That(json, Does.Not.Contain("CoBothMarked"));
        Assert.That(json, Does.Not.Contain("CoFooOnly"));
        var payload = (SymbolRelationshipsResult)result.SuccessData!;
        Assert.That(payload.Relationships, Is.Empty, "an empty hasAttribute result is an empty list, not null");
        Assert.That(payload.BroadenedKinds, Is.Null, "an empty hasAttribute result must skip broaden-on-empty, because it cannot honor the filter");
        Assert.That(payload.OtherData!.Any(n => n.Source == OtherDataItem.Sources.QuerySymbolRelationships), Is.True, "the broaden-skipped note is a QuerySymbolRelationships item on the payload");
    }

    [Test]
    public async Task Search_SymbolMode_WithHasAttribute_IsInvalidArgumentError()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search symbol hasAttribute rejection regression",
            mode: SearchMode.symbol,
            query: "SearchModeProbeImpl",
            hasAttribute: "CoBar", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.True, "An attribute-only parameter passed to mode symbol must be rejected.");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("ignores"));
        Assert.That(result.ErrorData?.Message, Does.Contain("hasAttribute"));
    }

    [Test]
    public async Task Search_AttributeMode_AttributeOnlyInTestProject_IncludeTestsFalseFindsNothing()
    {
        using var h = await CreateHarnessAsync();

        var withoutTests = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search attribute test-only attribute excluded regression",
            mode: SearchMode.attribute,
            query: "TestOnlyMarker",
            includeTests: false, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(withoutTests.IsError, Is.Not.True, withoutTests.ErrorData?.Message);
        Assert.That(Serialize(withoutTests.SuccessData), Does.Not.Contain("TestOnlyUsage"),
            "includeTests=false must find nothing for an attribute used only in a test project.");

        var withTests = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search attribute test-only attribute included regression",
            mode: SearchMode.attribute,
            query: "TestOnlyMarker",
            includeTests: true, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(withTests.IsError, Is.Not.True, withTests.ErrorData?.Message);
        Assert.That(Serialize(withTests.SuccessData), Does.Contain("TestOnlyUsage"),
            "includeTests=true must find the attribute used in the test project.");
    }

    [Test]
    public async Task FindTypesByAttribute_AttributeOnlyInTestProject_IncludeTestsFalseFindsNothing()
    {
        using var h = await CreateHarnessAsync();
        var usages = TestEngines.UsageQueryEngine(h.Workspace);

        var withoutTests = await usages.FindTypesByAttributeAsync("TestOnlyMarker", includeTests: false);
        Assert.That(withoutTests, Is.Empty, "includeTests=false must skip the test project when resolving typesWithAttribute.");

        var withTests = await usages.FindTypesByAttributeAsync("TestOnlyMarker", includeTests: true);
        Assert.That(withTests.Select(r => r.MemberName), Does.Contain("TestOnlyUsage"),
            "includeTests=true must report the type decorated in the test project.");
    }

    [Test]
    public async Task Search_ReferencesMode_WithFileGlob_IsInvalidArgumentError()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search references fileGlob rejection regression",
            mode: SearchMode.references,
            query: "SearchModeProbeImpl",
            fileGlob: "**/*.cs", maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        // fileGlob applies to text, symbol and declaration-kind modes; usage modes still refuse it (TODO in FindMisplacedSearchParameters).
        Assert.That(result.IsError, Is.True, "fileGlob passed to mode references must be rejected.");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("ignores"));
        Assert.That(result.ErrorData?.Message, Does.Contain("fileGlob"));
        Assert.That(result.ErrorData?.Message, Does.Contain("filePath"));
    }

    [Test]
    public async Task Search_ClassMode_WithMatchingFileGlob_IsNotRejectedAndListsTheClass()
    {
        using var h = await CreateHarnessAsync();
        await AssertSearchFindsAsync(h, SearchMode.@class, "SearchModeProbeImpl", "SearchModeProbeImpl");

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search class fileGlob accepted regression",
            mode: SearchMode.@class,
            query: "SearchModeProbeImpl",
            fileGlob: "**/*.cs", maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, "fileGlob is a valid filter for declaration-kind modes.");
        var symbols = ((SymbolListResult)result.SuccessData!).Symbols;
        Assert.That(symbols.Select(s => s.Name), Does.Contain("SearchModeProbeImpl"));
    }

    [Test]
    public async Task Search_ClassMode_WithFileGlobMatchingNoFile_IsNotAnErrorAndListsNothing()
    {
        using var h = await CreateHarnessAsync();
        await AssertSearchFindsAsync(h, SearchMode.@class, "SearchModeProbeImpl", "SearchModeProbeImpl");

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search class fileGlob matching no file regression",
            mode: SearchMode.@class,
            query: "SearchModeProbeImpl",
            fileGlob: "**/NoSuchFile.cs", maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, "zero matches is not an error: " + result.ErrorData?.Message);
        Assert.That(((SymbolListResult)result.SuccessData!).Symbols, Is.Empty,
            "the glob excludes the declaring file, so the class must not be listed.");
    }

    // The substring retry is a RetryInputsHint (exactMatch=false) rendered as the caller's own Search call: it carries the caller's fileGlob.
    [Test]
    public async Task Search_SymbolMode_ZeroExactMatchWithMatchingFileGlob_OffersExactMatchFalseRetryCarryingTheGlob()
    {
        using var h = await CreateHarnessAsync();
        await AssertSearchFindsAsync(h, SearchMode.symbol, "SearchModeProbeIm", "SearchModeProbeImpl", exactMatch: false);

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search symbol substring hint with matching fileGlob",
            mode: SearchMode.symbol,
            query: "SearchModeProbeIm",
            fileGlob: "**/*.cs", maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        Assert.That(((SymbolSearchResult)result.SuccessData!).Matches, Is.Empty);
        var retries = ((SymbolSearchResult)result.SuccessData!).Facts.OfType<RetryInputsHint>().ToList();
        var exactRetry = retries.Single(retry => retry.Set.ContainsKey("exactMatch"));
        Assert.That(exactRetry.Set, Is.EqualTo(new Dictionary<string, string> { ["exactMatch"] = "false" }));
        Assert.That(exactRetry.Remove, Is.Empty);
        Assert.That(exactRetry.FirstHit, Is.Not.Null, "the substring retry was verified, so its first hit is named");
        Assert.That(retries.Count(retry => retry.Set.ContainsKey("exactMatch")), Is.EqualTo(1),
            "one exactMatch retry: a second one would repeat the same call");
    }

    [Test]
    [Category("MessageTextSubject")]
    public async Task Search_SymbolMode_ZeroExactMatchWithNonMatchingFileGlob_OffersNoExactMatchFalseRetry()
    {
        using var h = await CreateHarnessAsync();
        await AssertSearchFindsAsync(h, SearchMode.symbol, "SearchModeProbeIm", "SearchModeProbeImpl", exactMatch: false);

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search symbol substring hint with excluding fileGlob",
            mode: SearchMode.symbol,
            query: "SearchModeProbeIm",
            fileGlob: "**/NoSuchFile.cs", maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        Assert.That(((SymbolSearchResult)result.SuccessData!).Matches, Is.Empty);
        var hintTexts = (result.Hints ?? []).Select(x => x.Text).ToList();
        Assert.That(hintTexts, Has.None.Contain("exactMatch=false would match"),
            "the substring match lies outside the glob, so no retry may be offered.");
    }

    [Test]
    public async Task Search_SymbolMode_WithMatchingFileGlob_FindsTheDeclaration()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search symbol fileGlob accepted regression",
            mode: SearchMode.symbol,
            query: "SearchModeProbeImpl",
            fileGlob: "**/*.cs", maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        var matches = ((SymbolSearchResult)result.SuccessData!).Matches;
        Assert.That(matches.Select(m => m.SymbolName), Does.Contain("SearchModeProbeImpl"));
    }

    [Test]
    public async Task Search_SymbolMode_WithFileGlobMatchingNoFile_FindsNothing()
    {
        using var h = await CreateHarnessAsync();
        await AssertSearchFindsAsync(h, SearchMode.symbol, "SearchModeProbeImpl", "SearchModeProbeImpl");

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search symbol fileGlob matching no file regression",
            mode: SearchMode.symbol,
            query: "SearchModeProbeImpl",
            fileGlob: "**/NoSuchFile.cs", maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, "zero matches is not an error: " + result.ErrorData?.Message);
        Assert.That(((SymbolSearchResult)result.SuccessData!).Matches, Is.Empty);
    }

    [Test]
    // Deliberate exception to the 101ec745 rule (a mode-irrelevant param is an InvalidArgument):
    // maxResults is only a cap, so ignoring it is harmless, and the rejection cost qwen3.5-9b a turn
    // 4 times in the 2026-11-10 10-chain batch.
    public async Task Search_ReferencesMode_WithMaxResults_IsIgnoredNotRejected()
    {
        using var h = await CreateHarnessAsync();
        await AssertSearchFindsAsync(h, SearchMode.method, "Target", "SearchModeProbeImpl");

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search references maxResults is ignored outside text mode",
            mode: SearchMode.references,
            query: "Target",
            maxResults: 5, fileGlob: null, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.ErrorData?.ErrorCode, Is.Not.EqualTo(FailureCode.InvalidArgument),
            "A text-only maxResults passed to mode references must be ignored, not rejected.");
    }

    [Test]
    public async Task Search_TextMode_WithContainingType_IsInvalidArgumentError()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search text containingType rejection regression",
            mode: SearchMode.text,
            query: "Target",
            containerName: "SearchModeProbeImpl", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.True, "A symbol-only containerName passed to mode text must be rejected.");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("ignores"));
        Assert.That(result.ErrorData?.Message, Does.Contain(RoslynSentinel.Common.Resolution.SelectorParameters.ContainerName));
    }

    [Test]
    public async Task Search_MethodMode_WithContainingType_KeepsOnlyDeclarationsInThatContainer()
    {
        using var h = await CreateHarnessAsync();
        await AssertSearchFindsAsync(h, SearchMode.method, "Target", "ISearchModeProbe");

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search method containingType container filter regression",
            mode: SearchMode.method,
            query: "Target",
            containerName: "SearchModeProbeImpl", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        Assert.That(Serialize(result.SuccessData), Does.Contain("SearchModeProbeImpl"),
            "containerName must keep the method declared in the named container.");
        Assert.That(Serialize(result.SuccessData), Does.Not.Contain("ISearchModeProbe"),
            "containerName must drop the same-named method declared in a different container.");
    }

    [Test]
    public async Task Search_ClassMode_PipeSeparatedQuery_ExactMatchReturnsEveryNamedDeclaration()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search class pipe alternatives exact match regression",
            mode: SearchMode.@class,
            query: "SearchModeProbeImpl|SearchModeProbeCaller", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        Assert.That(Serialize(result.SuccessData), Does.Contain("SearchModeProbeImpl"),
            "the first '|' alternative must match its class declaration.");
        Assert.That(Serialize(result.SuccessData), Does.Contain("SearchModeProbeCaller"),
            "the second '|' alternative must match its class declaration.");
    }

    [Test]
    public async Task Search_MethodMode_PipeSeparatedQuery_ExactMatchReturnsEveryNamedDeclaration()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search method pipe alternatives exact match regression",
            mode: SearchMode.method,
            query: "Target|Invoke", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        Assert.That(Serialize(result.SuccessData), Does.Contain("Target"),
            "the first '|' alternative must match its method declarations.");
        Assert.That(Serialize(result.SuccessData), Does.Contain("Invoke"),
            "the second '|' alternative must match its method declaration.");
    }

    [Test]
    public async Task Search_ClassMode_PipeSeparatedQuery_SubstringMatchReturnsEveryNamedDeclaration()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search class pipe alternatives substring match regression",
            mode: SearchMode.@class,
            query: "SearchModeProbeImp|SearchModeProbeCall",
            exactMatch: false, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        Assert.That(Serialize(result.SuccessData), Does.Contain("SearchModeProbeImpl"),
            "the first '|' substring alternative must match its class declaration.");
        Assert.That(Serialize(result.SuccessData), Does.Contain("SearchModeProbeCaller"),
            "the second '|' substring alternative must match its class declaration.");
    }

    [Test]
    public async Task Search_ClassMode_QueryWithoutPipe_IsOneExactName()
    {
        using var h = await CreateHarnessAsync();
        await AssertSearchFindsAsync(h, SearchMode.@class, "SearchModeProbeCaller", "SearchModeProbeCaller");
        await AssertSearchFindsAsync(h, SearchMode.@class, "SearchModeProbeImp", "SearchModeProbeImpl", exactMatch: false);

        var single = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search class single name without pipe regression",
            mode: SearchMode.@class,
            query: "SearchModeProbeImpl", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(single.IsError, Is.Not.True, single.ErrorData?.Message);
        Assert.That(Serialize(single.SuccessData), Does.Contain("SearchModeProbeImpl"),
            "a query without '|' must still match its exact class name.");
        Assert.That(Serialize(single.SuccessData), Does.Not.Contain("SearchModeProbeCaller"),
            "a query without '|' must not match other class names.");

        var partial = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search class partial name without pipe exact regression",
            mode: SearchMode.@class,
            query: "SearchModeProbeImp", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(partial.IsError, Is.Not.True, partial.ErrorData?.Message);
        Assert.That(((SymbolListResult)partial.SuccessData!).Symbols, Is.Empty,
            "without '|' and without exactMatch: false a partial name matches nothing.");
    }

    [Test]
    public async Task Search_DeclarationKindMode_WithContainingTypeMatchingNothing_ReportsNoDeclarationInContainer()
    {
        using var h = await CreateHarnessAsync();
        await AssertSearchFindsAsync(h, SearchMode.method, "Target", "SearchModeProbeImpl");

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search declaration-kind containingType no-match status regression",
            mode: SearchMode.method,
            query: "Target",
            containerName: "NoSuchContainerType", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        var notes = ((RoslynSentinel.Services.Core.Data.SymbolListResult)result.SuccessData!).OtherData ?? new List<RoslynSentinel.Common.OtherDataItem>();
        Assert.That(notes, Has.Some.Matches<RoslynSentinel.Common.OtherDataItem>(
            i => i.Source == RoslynSentinel.Common.OtherDataItem.Sources.Search && i.Severity == RoslynSentinel.Common.FindingSeverity.Info),
            "the no-declaration explanation is a Search note at Info");
        Assert.That(string.Join(" ", notes.Select(i => i.Message)), Does.Contain("No method declaration found with container 'NoSuchContainerType'"));
    }

    [Test]
    public async Task Search_ReferencesMode_WithSymbolKind_FiltersByKind()
    {
        using var h = await CreateHarnessAsync();

        var matching = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search references symbolKind filter regression",
            mode: SearchMode.references,
            query: "Target",
            containerName: "SearchModeProbeImpl",
            symbolKind: SymbolKindFilter.method, fileGlob: null, maxResults: 200, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));
        var rejected = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search references symbolKind filter regression",
            mode: SearchMode.references,
            query: "Target",
            containerName: "SearchModeProbeImpl",
            symbolKind: SymbolKindFilter.property, fileGlob: null, maxResults: 200, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(matching.IsError, Is.Not.True, matching.ErrorData?.Message);
        Assert.That(rejected.IsError, Is.True, "no property is named Target");
        Assert.That(rejected.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task Search_TextMode_WithSymbolKind_IsInvalidArgumentError()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search text symbolKind rejection regression",
            mode: SearchMode.text,
            query: "Target",
            symbolKind: SymbolKindFilter.method, fileGlob: null, maxResults: 200, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.True, "A symbolKind filter passed to mode text must be rejected.");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("symbolKind"));
    }

    [Test]
    public async Task Search_TextMode_WithHasAttribute_IsInvalidArgumentError()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search text hasAttribute rejection regression",
            mode: SearchMode.text,
            query: "Target",
            hasAttribute: "CoBar", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.True, "An attribute-only parameter passed to mode text must be rejected.");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("ignores"));
        Assert.That(result.ErrorData?.Message, Does.Contain("hasAttribute"));
    }

    [Test]
    public async Task Search_SymbolMode_WithContextSnippet_IsInvalidArgumentError()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search symbol contextSnippet rejection regression",
            mode: SearchMode.symbol,
            query: "SearchModeProbeImpl",
            contextSnippet: "public class SearchModeProbeImpl", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.True, "A references-only contextSnippet passed to mode symbol must be rejected.");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("ignores"));
        Assert.That(result.ErrorData?.Message, Does.Contain("contextSnippet"));
    }

    [Test]
    public async Task Search_TextMode_WithExactMatchFalse_IsInvalidArgumentError()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search text exactMatch rejection regression",
            mode: SearchMode.text,
            query: "Target",
            exactMatch: false, fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.True, "exactMatch false passed to mode text must be rejected.");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("ignores"));
        Assert.That(result.ErrorData?.Message, Does.Contain("exactMatch"));
    }

    [Test]
    public async Task Search_TextMode_WithFilePath_IsInvalidArgumentError()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search text filePath rejection regression",
            mode: SearchMode.text,
            query: "Target",
            filePath: ProbeFilePath(h), fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.True, "A symbol-only filePath passed to mode text must be rejected.");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("ignores"));
        Assert.That(result.ErrorData?.Message, Does.Contain("filePath"));
        Assert.That(result.ErrorData?.Message, Does.Contain("fileGlob"));
    }

    [Test]
    public async Task Search_ReferencesMode_WithProjectName_IsInvalidArgumentError()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search references projectName rejection regression",
            mode: SearchMode.references,
            query: "Target",
            projectName: "ContosoOrders.Core", fileGlob: null, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, contextLines: 0, ct: default));

        Assert.That(result.IsError, Is.True, "projectName passed to mode references must be rejected.");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(result.ErrorData?.Message, Does.Contain("ignores"));
        Assert.That(result.ErrorData?.Message, Does.Contain("projectName"));
    }

    [Test]
    public async Task Search_TextMode_ExplicitDefaults_AreNotRejected()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search text explicit default values not rejected regression",
            mode: SearchMode.text,
            query: "Target",
            maxResults: 200,
            contextLines: 0,
            symbolKind: SymbolKindFilter.any,
            exactMatch: true,
            filePath: null,
            fileGlob: "", containerName: null, containingNamespace: null, projectName: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, ct: default));

        Assert.That(result.IsError, Is.Not.True, "Default or blank values of mode-irrelevant parameters must not be rejected.");
        Assert.That(((TextSearchResult)result.SuccessData!).Matches, Is.Not.Empty, "The accepted call must have searched the solution.");
    }

    [Test]
    public async Task Search_SymbolMode_ExplicitDefaults_AreNotRejected()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search symbol explicit default values not rejected regression",
            mode: SearchMode.symbol,
            query: "Target",
            maxResults: 200,
            contextLines: 0, fileGlob: null, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, ct: default));

        Assert.That(result.IsError, Is.Not.True, "Default values of text-only parameters must not be rejected in mode symbol.");
        Assert.That(Serialize(result.SuccessData), Does.Contain("SearchModeProbe"), "The accepted call must have searched the solution.");
    }

    [Test]
    public async Task Search_TextMode_FileGlobAndContextLines_AreNotRejected()
    {
        using var h = await CreateHarnessAsync();

        var result = await TestCall.Run(() => h.Tools.Search.Search(
            reason: "search text fileGlob and contextLines positive control regression",
            mode: SearchMode.text,
            query: "Target",
            fileGlob: "**/*.cs",
            contextLines: 1, maxResults: 200, symbolKind: RoslynSentinel.Common.SymbolKindFilter.any, containerName: null, containingNamespace: null, projectName: null, exactMatch: true, filePath: null, contextSnippet: null, lineBefore: null, lineAfter: null, includeTests: false, hasAttribute: null, ct: default));

        Assert.That(result.IsError, Is.Not.True, result.ErrorData?.Message);
        Assert.That(((TextSearchResult)result.SuccessData!).Matches, Is.Not.Empty, "The fileGlob must match documents of the solution.");
    }
}
