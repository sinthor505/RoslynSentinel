using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.NotFound;

namespace RoslynSentinel.Tests.Services.Basic;

// Not-found text of the StructuralRefinementEngine lookups that moved onto the shared helpers (plan_not_found_error_orientation, Step 5e slice 2).
// Each producer is driven through the tool that hosts it: SyncTypeAndFilenameAsync through SyncTypeAndFilename (file miss, type miss with ranked
// candidates, no-candidate and nested-only cases), the three SafeDeleteSymbolAsync overloads through DeleteUnusedSymbol (file miss on the symbolName
// form, symbol-name miss with candidates and without, the contextSnippet-matches-none miss, the line/column position miss, and the handle form whose
// symbol is declared in another file). A refused call writes nothing: the file text of every document is compared before and after.
// Not covered: the "No symbol could be resolved ... at the matched location" throw, because a declaration node picked by name always resolves to a symbol.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class StructuralRefinementMissAdvancedTests
{
    private const string OrderFile = "Order.cs";

    private const string OtherFile = "Other.cs";

    private const string Mismatched = "Mismatched.cs";

    private const string MismatchedSource = "namespace TestProj;\n\npublic class HelperResult\n{\n    public bool Ok { get; set; }\n}\n\npublic class MainService\n{\n    public int Id { get; set; }\n}\n";

    private const string OrderSource = """
        namespace TestProj;

        public class Order
        {
            public int Id { get; set; }

            private string BuildInternalDebugLabel()
            {
                return "debug";
            }

            public int Rate() => 42;
        }
        """;

    private const string OtherSource = """
        namespace TestProj;

        public class Other
        {
            public int Count { get; set; }
        }
        """;

    private const string TwinsSource = """
        namespace TestProj;

        public class First
        {
            public void Run() { }
        }

        public class Second
        {
            public void Run() { }
        }

        public class Third
        {
            public int Other;
        }
        """;

    private const string NestedSource = """
        namespace TestProj;

        public class Outer
        {
            public class Inner
            {
            }
        }
        """;

    private static void AssertFactsAndOptionsOnly(string message)
    {
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(message, Does.Not.Contain("not found."), "No bare 'not found.' sentence.");
        Assert.That(message, Does.Not.Contain("Next:"), "No instruction prefix.");
    }

    // Runs one refused call over the given files: a NotFound error and every document untouched. Returns the error text and its facts.
    private static async Task<(string Message, IReadOnlyList<IEngineHint> Facts)> RunMissWithFactsAsync(Func<InMemoryWorkspace, Task<(bool IsError, string? Code, string? Message, IReadOnlyList<IEngineHint> Facts)>> call, params (string Name, string Source)[] files)
    {
        using var workspace = InMemoryWorkspace.Create(files);
        var before = files.Select(f => workspace.ReadText(f.Name)).ToList();
        var (isError, code, message, facts) = await call(workspace);
        Assert.That(isError, Is.True, message);
        Assert.That(code, Is.EqualTo(nameof(FailureCode.NotFound)), message);
        Assert.That(files.Select(f => workspace.ReadText(f.Name)).ToList(), Is.EqualTo(before), "A refused lookup must not write any file.");
        return (message ?? string.Empty, facts);
    }

    private static async Task<string> RunMissAsync(Func<InMemoryWorkspace, Task<(bool IsError, string? Code, string? Message, IReadOnlyList<IEngineHint> Facts)>> call, params (string Name, string Source)[] files) =>
        (await RunMissWithFactsAsync(call, files)).Message;

    private static async Task<(bool IsError, string? Code, string? Message, IReadOnlyList<IEngineHint> Facts)> SyncAsync(InMemoryWorkspace w, string relativePath, string? targetTypeName = null)
    {
        var r = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(w.Manager).SyncTypeAndFilename(reason: "test message", filePath: w.PathOf(relativePath), targetTypeName: targetTypeName));
        return (r.IsError, r.ErrorData?.ErrorCode.ToString(), r.ErrorData?.Message, r.Facts);
    }

    private static async Task<(bool IsError, string? Code, string? Message, IReadOnlyList<IEngineHint> Facts)> DeleteAsync(
        InMemoryWorkspace w, string relativePath, string? symbolName = null, string? contextSnippet = null, string projectName = "", string docCommentId = "", int line = 0, int column = 0)
    {
        var r = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(w.Manager).WorkspaceProjectManagement.DeleteUnusedSymbol(
            reason: "test message", filePath: w.PathOf(relativePath), projectName: projectName, docCommentId: docCommentId, symbolName: symbolName, contextSnippet: contextSnippet, line: line, column: column));
        return (r.IsError, r.ErrorData?.ErrorCode.ToString(), r.ErrorData?.Message, r.Facts);
    }

    // ---- SyncTypeAndFilename: SyncTypeAndFilenameAsync ----

    [Test]
    [Category("StructuralRefinementEngine")]
    public async Task SyncTypeAndFilename_MisspeltFile_OffersTheNearFileAsync()
    {
        var message = await RunMissAsync(w => SyncAsync(w, "Orders.cs"), (OrderFile, OrderSource));
        Assert.That(message, Does.Contain("was not found in the loaded solution"));
        Assert.That(message, Does.Contain("Did you mean one of these?"));
        Assert.That(message, Does.Contain("Order.cs"));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("StructuralRefinementEngine")]
    public async Task SyncTypeAndFilename_NoSimilarFile_StatesTheNoCandidateFactAsync()
    {
        var message = await RunMissAsync(w => SyncAsync(w, "Zzzqqq.cs"), (OrderFile, OrderSource));
        Assert.That(message, Does.Contain("No file in the solution has a similar name."));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("StructuralRefinementEngine")]
    public async Task SyncTypeAndFilename_MisspeltTypeName_OffersTheNearTypeAndListsTheDeclaredTypesAsync()
    {
        var (message, facts) = await RunMissWithFactsAsync(w => SyncAsync(w, Mismatched, "MainServce"), (Mismatched, MismatchedSource));
        var retry = facts.OfType<RetryTargetHint>().Single(r => r.Selection.Name == "MainService");
        Assert.That(retry.FailedValue, Is.EqualTo("MainServce"));
        Assert.That(retry.CorrectedValue, Is.EqualTo("MainService"));
        Assert.That(message, Does.Contain("Top-level types declared in"));
        Assert.That(message, Does.Contain("HelperResult, MainService"));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("StructuralRefinementEngine")]
    public async Task SyncTypeAndFilename_NoSimilarTypeName_StatesTheNoCandidateFactAsync()
    {
        using var workspace = InMemoryWorkspace.Create((Mismatched, MismatchedSource));
        var before = workspace.ReadText(Mismatched);
        var r = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringStructuralService>(workspace.Manager).SyncTypeAndFilename(reason: "test message", filePath: workspace.PathOf(Mismatched), targetTypeName: "Zzzqqq"));
        Assert.That(r.IsError, Is.True);
        Assert.That(r.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = r.ErrorData?.Message ?? string.Empty;
        DeclarationNotFoundAssert.HasHint(r.Facts, DeclarationNotFoundHintKey.NoSimilarName, workspace.PathOf(Mismatched));
        Assert.That(message, Does.Contain("Top-level types declared in"));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
        Assert.That(workspace.ReadText(Mismatched), Is.EqualTo(before), "A refused lookup must not write any file.");
    }

    [Test]
    [Category("StructuralRefinementEngine")]
    public async Task SyncTypeAndFilename_TypeDeclaredOnlyNested_StatesItIsNestedAsync()
    {
        var message = await RunMissAsync(w => SyncAsync(w, "Outer.cs", "Inner"), ("Outer.cs", NestedSource));
        Assert.That(message, Does.Contain("is declared in"));
        Assert.That(message, Does.Contain("only as a nested type"));
        AssertFactsAndOptionsOnly(message);
    }

    // ---- DeleteUnusedSymbol(symbolName): SafeDeleteSymbolAsync (name form) ----

    [Test]
    [Category("StructuralRefinementEngine")]
    public async Task DeleteUnusedSymbolByName_MisspeltFile_OffersTheNearFileAsync()
    {
        var message = await RunMissAsync(w => DeleteAsync(w, "Orders.cs", symbolName: "BuildInternalDebugLabel"), (OrderFile, OrderSource));
        Assert.That(message, Does.Contain("Did you mean one of these?"));
        Assert.That(message, Does.Contain("Order.cs"));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("StructuralRefinementEngine")]
    public async Task DeleteUnusedSymbolByName_NoSimilarFile_StatesTheNoCandidateFactAsync()
    {
        var message = await RunMissAsync(w => DeleteAsync(w, "Zzzqqq.cs", symbolName: "BuildInternalDebugLabel"), (OrderFile, OrderSource));
        Assert.That(message, Does.Contain("No file in the solution has a similar name."));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("StructuralRefinementEngine")]
    public async Task DeleteUnusedSymbolByName_MisspeltSymbol_OffersTheNearDeclaredNameAsync()
    {
        var (message, facts) = await RunMissWithFactsAsync(w => DeleteAsync(w, OrderFile, symbolName: "BuildInternalDebugLabl"), (OrderFile, OrderSource));
        var retry = facts.OfType<RetryTargetHint>().Single(r => r.Selection.Name == "BuildInternalDebugLabel");
        Assert.That(retry.FailedValue, Is.EqualTo("BuildInternalDebugLabl"));
        Assert.That(retry.CorrectedValue, Is.EqualTo("BuildInternalDebugLabel"));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("StructuralRefinementEngine")]
    public async Task DeleteUnusedSymbolByName_NoSimilarSymbol_StatesTheNoCandidateFactAsync()
    {
        using var workspace = InMemoryWorkspace.Create((OrderFile, OrderSource));
        var before = workspace.ReadText(OrderFile);
        var r = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceProjectManagement.DeleteUnusedSymbol(
            reason: "test message", filePath: workspace.PathOf(OrderFile), projectName: "", docCommentId: "", symbolName: "Zzzqqq", contextSnippet: null, line: 0, column: 0));
        Assert.That(r.IsError, Is.True);
        Assert.That(r.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = r.ErrorData?.Message ?? string.Empty;
        DeclarationNotFoundAssert.HasHint(r.Facts, DeclarationNotFoundHintKey.NoSimilarName, workspace.PathOf(OrderFile));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        AssertFactsAndOptionsOnly(message);
        Assert.That(workspace.ReadText(OrderFile), Is.EqualTo(before), "A refused lookup must not write any file.");
    }

    [Test]
    [Category("StructuralRefinementEngine")]
    public async Task DeleteUnusedSymbolByName_SnippetMatchesNoneOfTheDeclarations_StatesTheDeclarationLinesAndOffersAReadAsync()
    {
        using var workspace = InMemoryWorkspace.Create(("Twins.cs", TwinsSource));
        var before = workspace.ReadText("Twins.cs");
        var r = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceProjectManagement.DeleteUnusedSymbol(
            reason: "test message", filePath: workspace.PathOf("Twins.cs"), projectName: "", docCommentId: "", symbolName: "Run", contextSnippet: "public int Other;", line: 0, column: 0));

        Assert.That(r.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var read = r.Facts.OfType<ReadTargetHint>().Single();
        Assert.That(read.FilePath, Is.EqualTo(workspace.PathOf("Twins.cs")));
        Assert.That(read.StartLine, Is.EqualTo(5));
        Assert.That(workspace.ReadText("Twins.cs"), Is.EqualTo(before), "A refused lookup must not write any file.");
    }

    // ---- DeleteUnusedSymbol(line, column): SafeDeleteSymbolAsync (position form) ----

    [Test]
    [Category("StructuralRefinementEngine")]
    public async Task DeleteUnusedSymbolByPosition_MisspeltFile_OffersTheNearFileAsync()
    {
        var message = await RunMissAsync(w => DeleteAsync(w, "Orders.cs", line: 5, column: 5), (OrderFile, OrderSource));
        Assert.That(message, Does.Contain("Did you mean one of these?"));
        Assert.That(message, Does.Contain("Order.cs"));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("StructuralRefinementEngine")]
    public async Task DeleteUnusedSymbolByPosition_PositionOnALiteral_StatesFileAndPositionAndOffersTheOutlineAsync()
    {
        // Line 12 is "    public int Rate() => 42;": the 4 of 42 sits at column 26 and a numeric literal binds to no symbol.
        using var workspace = InMemoryWorkspace.Create((OrderFile, OrderSource));
        var before = workspace.ReadText(OrderFile);
        var r = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceProjectManagement.DeleteUnusedSymbol(
            reason: "test message", filePath: workspace.PathOf(OrderFile), projectName: "", docCommentId: "", symbolName: null, contextSnippet: null, line: 12, column: 26));

        Assert.That(r.IsError, Is.True);
        Assert.That(r.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = r.ErrorData?.Message ?? string.Empty;
        Assert.That(message, Does.Contain("No symbol was found at line 12, column 26 of"));
        Assert.That(message, Does.Contain("Order.cs"));
        DeclarationNotFoundAssert.HasHint(r.Facts, DeclarationNotFoundHintKey.NoSimilarName, workspace.PathOf(OrderFile));
        AssertFactsAndOptionsOnly(message);
        Assert.That(workspace.ReadText(OrderFile), Is.EqualTo(before), "A refused lookup must not write any file.");
    }

    // ---- DeleteUnusedSymbol(projectName, docCommentId): SafeDeleteSymbolAsync (handle form) ----

    [Test]
    [Category("StructuralRefinementEngine")]
    public async Task DeleteUnusedSymbolByHandle_FileThatDoesNotExist_OffersTheNearFileAsync()
    {
        var message = await RunMissAsync(
            w => DeleteAsync(w, "Orders.cs", projectName: "InMemoryProject", docCommentId: "M:TestProj.Order.BuildInternalDebugLabel"), (OrderFile, OrderSource));
        Assert.That(message, Does.Contain("Did you mean one of these?"));
        Assert.That(message, Does.Contain("Order.cs"));
        AssertFactsAndOptionsOnly(message);
    }

    [Test]
    [Category("StructuralRefinementEngine")]
    public async Task DeleteUnusedSymbolByHandle_SymbolDeclaredInAnotherFile_NamesTheDeclaringFileAndOffersASearchAsync()
    {
        using var workspace = InMemoryWorkspace.Create((OrderFile, OrderSource), (OtherFile, OtherSource));
        var before = workspace.ReadText(OtherFile);
        var r = await TestCall.Run(() => RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(workspace.Manager).WorkspaceProjectManagement.DeleteUnusedSymbol(
            reason: "test message", filePath: workspace.PathOf(OtherFile), projectName: "InMemoryProject", docCommentId: "M:TestProj.Order.BuildInternalDebugLabel", symbolName: null, contextSnippet: null, line: 0, column: 0));

        Assert.That(r.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var missing = r.Facts.OfType<TargetNotFoundHint>().Single();
        Assert.That(missing.Key, Is.EqualTo(TargetNotFoundHintKey.Symbol));
        Assert.That(missing.MissingTargetName, Is.EqualTo("BuildInternalDebugLabel"));
        Assert.That(workspace.ReadText(OtherFile), Is.EqualTo(before), "A refused lookup must not write any file.");
    }
}
