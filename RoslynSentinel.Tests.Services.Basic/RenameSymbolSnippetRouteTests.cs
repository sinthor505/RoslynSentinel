using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using NUnit.Framework;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using static RoslynSentinel.Tests.Support.Sources;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

// RenameSymbol's snippet route (filePath + contextSnippet + symbolName; plan_parameter_rename Steps 5-6), in-memory
// (FakeWorkspaceManager). Outcomes are asserted by ToolErrorCode and typed RenameSymbolView fields; success is checked by the
// exact resulting source and by binding on the compiled project. Failure tests assert that nothing was written.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class RenameSymbolSnippetRouteTests
{
    private const string ApiSource =
        "namespace TestProj;\n\n" +
        "public static class Api\n{\n" +
        "    public static string Find(string? containingType = null) => containingType ?? \"\";\n\n" +
        "    public static string Run(string? containingType = null)\n" +
        "        => Find(containingType: containingType);\n" +
        "}\n";

    private const string ApiFindRenamed =
        "namespace TestProj;\n\n" +
        "public static class Api\n{\n" +
        "    public static string Find(string? Scope = null) => Scope ?? \"\";\n\n" +
        "    public static string Run(string? containingType = null)\n" +
        "        => Find(Scope: containingType);\n" +
        "}\n";

    private const string ApiRunRenamed =
        "namespace TestProj;\n\n" +
        "public static class Api\n{\n" +
        "    public static string Find(string? containingType = null) => containingType ?? \"\";\n\n" +
        "    public static string Run(string? Scope = null)\n" +
        "        => Find(containingType: Scope);\n" +
        "}\n";

    private static readonly string ApiText = Crlf(ApiSource);

    // Lines of ApiSource: 5 = Find's declaration, 7 = Run's declaration, 8 = the call whose label and value are both "containingType".
    private const int FindDeclarationLine = 5;
    private const int RunDeclarationLine = 7;

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task Parameter_RenamesAcrossProjects()
    {
        const string libSource =
            "namespace Upstream;\n\n" +
            "public static class Lib\n{\n" +
            "    /// <summary>Wraps <paramref name=\"value\"/>.</summary>\n" +
            "    /// <param name=\"value\">The value to wrap.</param>\n" +
            "    public static string Show(string value) => \"[\" + value + \"]\";\n" +
            "}\n";
        const string libRenamed =
            "namespace Upstream;\n\n" +
            "public static class Lib\n{\n" +
            "    /// <summary>Wraps <paramref name=\"label\"/>.</summary>\n" +
            "    /// <param name=\"label\">The value to wrap.</param>\n" +
            "    public static string Show(string label) => \"[\" + label + \"]\";\n" +
            "}\n";
        const string useSource =
            "using Upstream;\n\nnamespace Downstream;\n\n" +
            "public static class Use\n{\n" +
            "    public static string Go() => Lib.Show(value: \"x\");\n" +
            "}\n";
        const string useRenamed =
            "using Upstream;\n\nnamespace Downstream;\n\n" +
            "public static class Use\n{\n" +
            "    public static string Go() => Lib.Show(label: \"x\");\n" +
            "}\n";
        using var workspace = InMemoryWorkspace.CreateTwoProject(
            "Upstream", new[] { ("Lib.cs", Crlf(libSource)) },
            "Downstream", new[] { ("Use.cs", Crlf(useSource)) });
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.RenameSymbol(
            reason: "test message",
            newName: "label",
            filePath: workspace.PathOf("Upstream/Lib.cs"),
            contextSnippet: "public static string Show(string value) => \"[\" + value + \"]\";",
            symbolName: "value", projectName: null, docCommentId: null));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(ViewOf(result).ChangeId, Is.Not.Null);
        Assert.That(workspace.ReadText("Upstream/Lib.cs"), Is.EqualTo(Crlf(libRenamed)));
        Assert.That(workspace.ReadText("Downstream/Use.cs"), Is.EqualTo(Crlf(useRenamed)));

        // The named argument in the other project binds to the renamed parameter: no compile error, and the bound method
        // has a parameter called "label".
        var downstream = DocumentOf(workspace, "Downstream/Use.cs");
        Assert.That(await CompileErrorIdsAsync(downstream), Is.Empty);
        var model = await downstream.GetSemanticModelAsync();
        var call = (await downstream.GetSyntaxRootAsync())!.DescendantNodes().OfType<InvocationExpressionSyntax>().Single();
        var method = (IMethodSymbol)model!.GetSymbolInfo(call).Symbol!;
        Assert.That(method.Parameters.Select(p => p.Name).ToList(), Is.EqualTo(new[] { "label" }));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task BothSelectors_IsInvalidArgument()
    {
        using var workspace = InMemoryWorkspace.Create(("Api.cs", ApiText));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.RenameSymbol(
            reason: "test message",
            newName: "Scope",
            projectName: "InMemoryProject",
            docCommentId: "M:TestProj.Api.Find",
            filePath: workspace.PathOf("Api.cs"),
            contextSnippet: "public static string Find(string? containingType = null) => containingType ?? \"\";",
            symbolName: "containingType"));

        Assert.That(result.IsError, Is.True);
        ErrorAssert.Is(result.ErrorData, FailureCode.InvalidArgument);
        Assert.That(workspace.ReadText("Api.cs"), Is.EqualTo(ApiText));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task NoSelector_IsInvalidArgument()
    {
        using var workspace = InMemoryWorkspace.Create(("Api.cs", ApiText));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.RenameSymbol(reason: "test message", newName: "Scope", projectName: null, docCommentId: null));

        Assert.That(result.IsError, Is.True);
        ErrorAssert.Is(result.ErrorData, FailureCode.InvalidArgument);
        Assert.That(workspace.ReadText("Api.cs"), Is.EqualTo(ApiText));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task SnippetWithoutSymbolName_IsInvalidArgument()
    {
        using var workspace = InMemoryWorkspace.Create(("Api.cs", ApiText));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.RenameSymbol(
            reason: "test message",
            newName: "Scope",
            filePath: workspace.PathOf("Api.cs"),
            contextSnippet: "public static string Find(string? containingType = null) => containingType ?? \"\";", projectName: null, docCommentId: null));

        Assert.That(result.IsError, Is.True);
        ErrorAssert.Is(result.ErrorData, FailureCode.InvalidArgument);
        Assert.That(workspace.ReadText("Api.cs"), Is.EqualTo(ApiText));
    }

    [TestCase(false)]
    [TestCase(true)]
    [Category("RefactoringSignatureTools")]
    public async Task Collision_IsRefused_DryRunToo(bool dryRun)
    {
        const string pairSource =
            "namespace TestProj;\n\npublic static class Pair\n{\n" +
            "    public static string Join(string left, string right) => left + right;\n" +
            "}\n";
        using var workspace = InMemoryWorkspace.Create(("Pair.cs", Crlf(pairSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);

        // Renaming left to right duplicates the existing parameter: the compile gate refuses it, dry run included.
        var result = await TestCall.Run(() => tools.RenameSymbol(
            reason: "test message",
            newName: "right",
            filePath: workspace.PathOf("Pair.cs"),
            contextSnippet: "public static string Join(string left, string right) => left + right;",
            symbolName: "left",
            dryRun: dryRun, projectName: null, docCommentId: null));

        Assert.That(result.IsError, Is.True);
        ErrorAssert.Is(result.ErrorData, FailureCode.ValidationFailed);
        Assert.That(workspace.ReadText("Pair.cs"), Is.EqualTo(Crlf(pairSource)));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task Parameter_NoRenamedEffect_UpdatedHandleNull()
    {
        using var workspace = InMemoryWorkspace.Create(("Api.cs", ApiText));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.RenameSymbol(
            reason: "test message",
            newName: "Scope",
            filePath: workspace.PathOf("Api.cs"),
            contextSnippet: "public static string Find(string? containingType = null) => containingType ?? \"\";",
            symbolName: "containingType", projectName: null, docCommentId: null));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        // A parameter has no doc-comment id, so no updatedHandle is returned. The "no Renamed edit effect" half of this plan's
        // T18 is not asserted here: effects are committed only by the real write chokepoint, which this in-memory fixture
        // does not use (the Harness.OnDisk fixture in RenameSymbolRenamesFileTests is private to that file).
        Assert.That(ViewOf(result).UpdatedHandle, Is.Null);
        Assert.That(workspace.ReadText("Api.cs"), Is.EqualTo(Crlf(ApiFindRenamed)));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task StringLiteral_ReportedInStringBucket()
    {
        const string literalSource =
            "namespace TestProj;\n\npublic static class Api\n{\n" +
            "    public static string Find(string? containingType = null) => containingType ?? \"containingType\";\n" +
            "}\n";
        const string literalRenamed =
            "namespace TestProj;\n\npublic static class Api\n{\n" +
            "    public static string Find(string? Scope = null) => Scope ?? \"containingType\";\n" +
            "}\n";
        using var workspace = InMemoryWorkspace.Create(("Api.cs", Crlf(literalSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.RenameSymbol(
            reason: "test message",
            newName: "Scope",
            filePath: workspace.PathOf("Api.cs"),
            contextSnippet: "public static string Find(string? containingType = null) => containingType ?? \"containingType\";",
            symbolName: "containingType", projectName: null, docCommentId: null));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        // The literal is reported, never rewritten (D6).
        Assert.That(workspace.ReadText("Api.cs"), Is.EqualTo(Crlf(literalRenamed)));
        var residual = ViewOf(result).ResidualMentions;
        Assert.That(residual, Is.Not.Null);
        Assert.That(residual!.ByBucket.GetValueOrDefault("string"), Is.GreaterThanOrEqualTo(1));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task Counterparts_ListedInResult()
    {
        const string finderSource =
            "namespace TestProj;\n\n" +
            "public interface IFinder\n{\n" +
            "    string Find(string value);\n" +
            "}\n\n" +
            "public sealed class Finder : IFinder\n{\n" +
            "    public string Find(string value) => value;\n" +
            "}\n";
        const string finderRenamed =
            "namespace TestProj;\n\n" +
            "public interface IFinder\n{\n" +
            "    string Find(string label);\n" +
            "}\n\n" +
            "public sealed class Finder : IFinder\n{\n" +
            "    public string Find(string label) => label;\n" +
            "}\n";
        using var workspace = InMemoryWorkspace.Create(("Finder.cs", Crlf(finderSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.RenameSymbol(
            reason: "test message",
            newName: "label",
            filePath: workspace.PathOf("Finder.cs"),
            contextSnippet: "public string Find(string value) => value;",
            symbolName: "value", projectName: null, docCommentId: null));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(workspace.ReadText("Finder.cs"), Is.EqualTo(Crlf(finderRenamed)));
        var counterparts = ViewOf(result).Counterparts;
        Assert.That(counterparts, Is.Not.Null);
        var row = counterparts!.Single();
        Assert.That(row.Line, Is.EqualTo(5), "the interface declaration of Find is on line 5");
        Assert.That(row.Outcome, Is.EqualTo(ItemOutcome.Succeeded));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task ProjectNameOptional_OnSnippetRoute()
    {
        using var workspace = InMemoryWorkspace.Create(("Api.cs", ApiText));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);

        // No projectName is passed: the snippet route resolves the file's own project.
        var result = await TestCall.Run(() => tools.RenameSymbol(
            reason: "test message",
            newName: "Scope",
            filePath: workspace.PathOf("Api.cs"),
            contextSnippet: "public static string Find(string? containingType = null) => containingType ?? \"\";",
            symbolName: "containingType", projectName: null, docCommentId: null));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(workspace.ReadText("Api.cs"), Is.EqualTo(Crlf(ApiFindRenamed)));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task SnippetWithoutTheName_IsNotFound()
    {
        using var workspace = InMemoryWorkspace.Create(("Api.cs", ApiText));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.RenameSymbol(
            reason: "test message",
            newName: "Scope",
            filePath: workspace.PathOf("Api.cs"),
            contextSnippet: "public static string Find(string? containingType = null) => containingType ?? \"\";",
            symbolName: "nosuch", projectName: null, docCommentId: null));

        Assert.That(result.IsError, Is.True);
        ErrorAssert.Is(result.ErrorData, FailureCode.NotFound);
        var read = result.ErrorData!.Facts.OfType<ReadTargetHint>().Single();
        Assert.That(read.FilePath, Is.EqualTo(workspace.PathOf("Api.cs")));
        Assert.That(workspace.ReadText("Api.cs"), Is.EqualTo(ApiText));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task DocCommentIdWithoutProjectName_CarriesTheSymbolSearchFact()
    {
        using var workspace = InMemoryWorkspace.Create(("Api.cs", ApiText));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.RenameSymbol(
            reason: "test message",
            newName: "Scope",
            docCommentId: "M:TestProj.Api.Find(System.String)", projectName: null));

        ErrorAssert.Is(result.ErrorData, FailureCode.InvalidArgument);
        var search = result.ErrorData!.Facts.OfType<NameSearchHint>().Single();
        Assert.That((search.Mode, search.Query), Is.EqualTo((SearchMode.symbol, "Find")));
        Assert.That(workspace.ReadText("Api.cs"), Is.EqualTo(ApiText));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task NamedArgumentLabelAndValue_IsAmbiguousWithResolvableRows()
    {
        using var workspace = InMemoryWorkspace.Create(("Api.cs", ApiText));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);

        // "containingType" is both the label of Find's parameter and the value (Run's parameter) on this line.
        var ambiguous = await TestCall.Run(() => tools.RenameSymbol(
            reason: "test message",
            newName: "Scope",
            filePath: workspace.PathOf("Api.cs"),
            contextSnippet: "Find(containingType: containingType)",
            symbolName: "containingType", projectName: null, docCommentId: null));

        ErrorAssert.Is(ambiguous.ErrorData, FailureCode.Ambiguous);
        Assert.That(workspace.ReadText("Api.cs"), Is.EqualTo(ApiText));
        var rows = ambiguous.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().OrderBy(r => r.Line).ToList();
        Assert.That(rows.Select(r => r.Line).ToList(), Is.EqualTo(new[] { FindDeclarationLine, RunDeclarationLine }));

        // Each row's selection is a verified retry: a fresh workspace, the selection's file and snippet, and the same
        // symbolName, renames exactly that row's declaration. The FilePath sits under the first workspace's root, so it is
        // mapped to the fresh workspace's root by its position there (each InMemoryWorkspace uses its own temp folder).
        string[] expectedAfterRow = [ApiFindRenamed, ApiRunRenamed];
        for (var index = 0; index < rows.Count; index++)
        {
            var row = rows[index];
            using var fresh = InMemoryWorkspace.Create(("Api.cs", ApiText));
            var freshTools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(fresh.Manager);

            var selection = row.Selections!.Single();
            var result = await TestCall.Run(() => freshTools.RenameSymbol(
                reason: "test message",
                newName: "Scope",
                filePath: MapIntoWorkspace(workspace, fresh, selection.FilePath!),
                contextSnippet: selection.ContextSnippet,
                symbolName: "containingType", projectName: null, docCommentId: null));

            Assert.That(result.IsError, Is.False, $"row at line {row.Line}: {result.ErrorData?.Message}");
            Assert.That(fresh.ReadText("Api.cs"), Is.EqualTo(Crlf(expectedAfterRow[index])), $"row at line {row.Line}");
        }
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task ProjectNameWithoutTheLinkedFile_RefusesWithARetryFactPerContainingProject()
    {
        using var workspace = InMemoryWorkspace.Create();
        var sharedPath = workspace.PathOf("Shared.cs");
        // Shared.cs is linked into ProjectA and ProjectB; ProjectC is a third project that does not contain it.
        workspace.Manager.SetTestSolution(TestSolutionBuilder.CreateSolution(
            Path.GetDirectoryName(sharedPath)!,
            new TestProjectSpec("ProjectA", [], [new TestSourceFile("Shared.cs", ApiSource, sharedPath)]),
            new TestProjectSpec("ProjectB", [], [new TestSourceFile("Shared.cs", ApiSource, sharedPath)]),
            new TestProjectSpec("ProjectC", [], [])));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        const string snippet = "public static string Find(string? containingType = null)";

        var refused = await TestCall.Run(() => tools.RenameSymbol(
            reason: "test message",
            projectName: "ProjectC",
            newName: "Scope",
            filePath: sharedPath,
            contextSnippet: snippet,
            symbolName: "containingType", docCommentId: null));

        ErrorAssert.Is(refused.ErrorData, FailureCode.InvalidArgument);
        var retries = refused.ErrorData!.Facts.OfType<RetryInputsHint>().ToList();
        Assert.That(retries.Select(r => r.Set["projectName"]).Order().ToList(), Is.EqualTo(new[] { "ProjectA", "ProjectB" }));
        Assert.That(retries.Select(r => r.Remove.Count), Is.All.Zero);

        // The retry for ProjectA succeeds as one call: the projectName picks that copy of the linked file.
        var retry = await TestCall.Run(() => tools.RenameSymbol(
            reason: "test message",
            projectName: "ProjectA",
            newName: "Scope",
            filePath: sharedPath,
            contextSnippet: snippet,
            symbolName: "containingType", docCommentId: null));

        Assert.That(retry.IsError, Is.False, retry.ErrorData?.Message);
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task DeclarationInAnotherFile_RowSelectsThatFile()
    {
        const string libSource =
            "namespace TestProj;\n\npublic static class Api\n{\n" +
            "    public static string Find(string? label = null) => label ?? \"\";\n" +
            "}\n";
        const string libRenamed =
            "namespace TestProj;\n\npublic static class Api\n{\n" +
            "    public static string Find(string? Scope = null) => Scope ?? \"\";\n" +
            "}\n";
        const string callerSource =
            "namespace TestProj;\n\npublic static class Caller\n{\n" +
            "    public static string Run(string? label = null)\n" +
            "        => Api.Find(label: label);\n" +
            "}\n";
        const string callerAfterLib =
            "namespace TestProj;\n\npublic static class Caller\n{\n" +
            "    public static string Run(string? label = null)\n" +
            "        => Api.Find(Scope: label);\n" +
            "}\n";
        const string callerRenamed =
            "namespace TestProj;\n\npublic static class Caller\n{\n" +
            "    public static string Run(string? Scope = null)\n" +
            "        => Api.Find(label: Scope);\n" +
            "}\n";
        (string, string)[] files = [("Api.cs", Crlf(libSource)), ("Caller.cs", Crlf(callerSource))];
        using var workspace = InMemoryWorkspace.Create(files);
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);

        var ambiguous = await TestCall.Run(() => tools.RenameSymbol(
            reason: "test message",
            newName: "Scope",
            filePath: workspace.PathOf("Caller.cs"),
            contextSnippet: "Api.Find(label: label)",
            symbolName: "label", projectName: null, docCommentId: null));

        ErrorAssert.Is(ambiguous.ErrorData, FailureCode.Ambiguous);
        var rows = ambiguous.ErrorData!.StructuredDetail!.Cast<AmbiguousCandidate>().OrderBy(r => Path.GetFileName(r.FilePath)).ToList();
        Assert.That(rows.Select(r => Path.GetFileName(r.FilePath)).ToList(), Is.EqualTo(new[] { "Api.cs", "Caller.cs" }));

        (string Lib, string Caller)[] expectedAfterRow = [(libRenamed, callerAfterLib), (libSource, callerRenamed)];
        for (var index = 0; index < rows.Count; index++)
        {
            using var fresh = InMemoryWorkspace.Create(files);
            var freshTools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(fresh.Manager);
            var selection = rows[index].Selections!.Single();

            var result = await TestCall.Run(() => freshTools.RenameSymbol(
                reason: "test message",
                newName: "Scope",
                filePath: MapIntoWorkspace(workspace, fresh, selection.FilePath!),
                contextSnippet: selection.ContextSnippet,
                symbolName: "label", projectName: null, docCommentId: null));

            Assert.That(result.IsError, Is.False, $"row {index}: {result.ErrorData?.Message}");
            Assert.That(fresh.ReadText("Api.cs"), Is.EqualTo(Crlf(expectedAfterRow[index].Lib)), $"row {index}");
            Assert.That(fresh.ReadText("Caller.cs"), Is.EqualTo(Crlf(expectedAfterRow[index].Caller)), $"row {index}");
        }
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task RecordPositionalParameter_RenamesParameterAndProperty()
    {
        const string moneySource =
            "namespace TestProj;\n\n" +
            "public sealed record Money(decimal Amount)\n{\n" +
            "    public static Money Make() => new Money(Amount: 3m);\n" +
            "}\n\n" +
            "public static class Use\n{\n" +
            "    public static decimal Read(Money m) => m.Amount;\n" +
            "}\n";
        const string moneyRenamed =
            "namespace TestProj;\n\n" +
            "public sealed record Money(decimal Total)\n{\n" +
            "    public static Money Make() => new Money(Total: 3m);\n" +
            "}\n\n" +
            "public static class Use\n{\n" +
            "    public static decimal Read(Money m) => m.Total;\n" +
            "}\n";
        using var workspace = InMemoryWorkspace.Create(("Money.cs", Crlf(moneySource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.RenameSymbol(
            reason: "test message",
            newName: "Total",
            filePath: workspace.PathOf("Money.cs"),
            contextSnippet: "public sealed record Money(decimal Amount)",
            symbolName: "Amount", projectName: null, docCommentId: null));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(workspace.ReadText("Money.cs"), Is.EqualTo(Crlf(moneyRenamed)));

        // The member access and the record's property bind to the new name, and the project compiles.
        var document = DocumentOf(workspace, "Money.cs");
        Assert.That(await CompileErrorIdsAsync(document), Is.Empty);
        var root = (await document.GetSyntaxRootAsync())!;
        var model = (await document.GetSemanticModelAsync())!;
        var access = root.DescendantNodes().OfType<MemberAccessExpressionSyntax>().Single();
        Assert.That(model.GetSymbolInfo(access).Symbol?.Name, Is.EqualTo("Total"));
        var record = root.DescendantNodes().OfType<RecordDeclarationSyntax>().Single();
        var recordSymbol = (INamedTypeSymbol)model.GetDeclaredSymbol(record)!;
        Assert.That(recordSymbol.GetMembers("Total").OfType<IPropertySymbol>().Count(), Is.EqualTo(1));
    }

    private static RenameSymbolView ViewOf(SentinelCallToolResult<object> result) =>
        (RenameSymbolView)result.SuccessData!;

    private static Document DocumentOf(InMemoryWorkspace workspace, string relativePath)
    {
        var solution = workspace.Manager.CurrentSolution ?? throw new InvalidOperationException("No solution.");
        var documentId = solution.GetDocumentIdsWithFilePath(workspace.PathOf(relativePath)).Single();
        return solution.GetDocument(documentId)!;
    }

    private static async Task<IReadOnlyList<string>> CompileErrorIdsAsync(Document document)
    {
        var compilation = await document.Project.GetCompilationAsync() ?? throw new InvalidOperationException("No compilation.");
        return compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .Select(d => d.Id)
            .ToList();
    }

    // Maps a path under one InMemoryWorkspace's root to the same relative place under another workspace's root.
    private static string MapIntoWorkspace(InMemoryWorkspace from, InMemoryWorkspace to, string path)
    {
        var fromRoot = Path.GetDirectoryName(from.PathOf("Api.cs"))!;
        return to.PathOf(Path.GetRelativePath(fromRoot, path));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task ExtensionDeclarationAndReducedCallInSnippet_RenamesOneSymbol()
    {
        const string extSource =
            "namespace TestProj;\n\n" +
            "public static class Ext { public static string Twice(this string s) => s + s; public static string Use() => \"x\".Twice(); }\n";
        const string extRenamed =
            "namespace TestProj;\n\n" +
            "public static class Ext { public static string Double(this string s) => s + s; public static string Use() => \"x\".Double(); }\n";
        using var workspace = InMemoryWorkspace.Create(("Ext.cs", Crlf(extSource)));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.RenameSymbol(
            reason: "test message",
            newName: "Double",
            filePath: workspace.PathOf("Ext.cs"),
            contextSnippet: "public static class Ext { public static string Twice(this string s) => s + s; public static string Use() => \"x\".Twice(); }",
            symbolName: "Twice", projectName: null, docCommentId: null));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(workspace.ReadText("Ext.cs"), Is.EqualTo(Crlf(extRenamed)));
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task SnippetAtUseInAnotherProject_UpdatedHandleNamesTheDeclaringProject()
    {
        const string libSource =
            "namespace Upstream;\n\n" +
            "public static class Lib\n{\n" +
            "    public static string Show(string value) => \"[\" + value + \"]\";\n" +
            "}\n";
        const string useSource =
            "using Upstream;\n\nnamespace Downstream;\n\n" +
            "public static class Use\n{\n" +
            "    public static string Go() => Lib.Show(value: \"x\");\n" +
            "}\n";
        using var workspace = InMemoryWorkspace.CreateTwoProject(
            "Upstream", new[] { ("Lib.cs", Crlf(libSource)) },
            "Downstream", new[] { ("Use.cs", Crlf(useSource)) });
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.RenameSymbol(
            reason: "test message",
            newName: "Display",
            filePath: workspace.PathOf("Downstream/Use.cs"),
            contextSnippet: "public static string Go() => Lib.Show(value: \"x\");",
            symbolName: "Show", projectName: null, docCommentId: null));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(ViewOf(result).UpdatedHandle?.ProjectName, Is.EqualTo("Upstream"));
    }
}
