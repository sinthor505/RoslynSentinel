using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;

using Microsoft.CodeAnalysis;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

// Tool-level coverage of ChangeSignature with parameter renames (plan_parameter_rename_phase2, Step 12).
// Asserts are structured: outcome codes, counterpart and mention fields, the compiled solution and exact source.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class ChangeSignatureRenameToolTests
{
    private static readonly string TwoParameterCalc = Lines("public class Calc", "{", "    public int Add(int a, int b) => a;", "}");

    private static string Lines(params string[] lines) => string.Join("\r\n", lines);

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task RenameOnly_InterfacePair_OneCall()
    {
        var callerSource = Lines("public class Caller", "{", "    public void Go(IRunner r) => r.Run(1, 2);", "}");
        using var workspace = InMemoryWorkspace.Create(
            ("IRunner.cs", Lines("public interface IRunner", "{", "    void Run(int a, int b);", "}")),
            ("Runner.cs", Lines("public class Runner : IRunner", "{", "    public void Run(int a, int b) { }", "}")),
            ("Caller.cs", callerSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("IRunner.cs"), methodName: "Run",
            parameters: new[] { new ChangeSignatureParameterInput(OriginalIndex: 0, Name: "first"), new ChangeSignatureParameterInput(OriginalIndex: 1, Name: "second") });

        Assert.That(ServiceError.IsError(result), Is.False);
        var view = result;
        Assert.That(view.ChangeId, Is.Not.Null.And.Not.Empty);
        Assert.That(view.Counterparts, Is.Not.Null);
        Assert.That(view.Counterparts!.Select(c => Path.GetFileName(c.FilePath)), Does.Contain("Runner.cs"));
        Assert.That(await CompilationErrorIdsAsync(workspace), Is.Empty);
        Assert.That(await SignaturesOfAsync(workspace, "IRunner", "Run"), Is.EqualTo(new[] { "Run(int first, int second)" }));
        Assert.That(await SignaturesOfAsync(workspace, "Runner", "Run"), Is.EqualTo(new[] { "Run(int first, int second)" }));
        Assert.That(workspace.ReadText("Caller.cs"), Is.EqualTo(callerSource));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task RenameAndRemove_ResidualMentions_ListStringHit()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Calc.cs", Lines(
                "public class Calc",
                "{",
                "    public int Add(int a, int b, int c) => a + c;",
                "    public string Describe() => \"a\";",
                "}")));
        // A solution root lets the full mention rows be stored, which is what the StoredMentionsHint facts name.
        workspace.Manager.SolutionPath = workspace.PathOf("Test.sln");
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Calc.cs"), methodName: "Add",
            parameters: new[] { new ChangeSignatureParameterInput(OriginalIndex: 0, Name: "x"), new ChangeSignatureParameterInput(OriginalIndex: 2) });

        Assert.That(ServiceError.IsError(result), Is.False);
        var residual = result.ResidualMentions;
        Assert.That(residual, Is.Not.Null);
        var entry = residual!.Single(e => e.OldName == "a");
        Assert.That(entry.Mentions.ByBucket.GetValueOrDefault("string"), Is.GreaterThan(0));
        Assert.That(result.Facts.OfType<StoredMentionsHint>().Select(fact => fact.Bucket), Is.EquivalentTo(residual.SelectMany(e => e.Mentions.ByBucket.Keys)));
        Directory.Delete(Path.GetDirectoryName(workspace.PathOf("Test.sln"))!, recursive: true);
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task ReorderOnly_OmitsCounterpartsAndMentions()
    {
        using var workspace = InMemoryWorkspace.Create(("Calc.cs", TwoParameterCalc));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Calc.cs"), methodName: "Add",
            parameters: new[] { new ChangeSignatureParameterInput(OriginalIndex: 1), new ChangeSignatureParameterInput(OriginalIndex: 0) });

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(result.Counterparts, Is.Null);
        Assert.That(result.ResidualMentions, Is.Null);
    }

    [TestCase("string", null)]
    [TestCase(null, "1bad")]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task TypeChange_And_InvalidName_AreRefused(string? newType, string? newName)
    {
        using var workspace = InMemoryWorkspace.Create(("Calc.cs", TwoParameterCalc));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await ServiceError.ExpectAsync(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Calc.cs"), methodName: "Add",
            parameters: new[] { new ChangeSignatureParameterInput(OriginalIndex: 0, Name: newName, Type: newType), new ChangeSignatureParameterInput(OriginalIndex: 1) }));

        ErrorAssert.Is(result, FailureCode.InvalidArgument);
        Assert.That(workspace.ReadText("Calc.cs"), Is.EqualTo(TwoParameterCalc));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task RetypedUnnamedEntry_OnPrimaryConstructor_IsRefused()
    {
        var source = Lines("public record Person(string Name)", "{", "}");
        using var workspace = InMemoryWorkspace.Create(("Person.cs", source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await ServiceError.ExpectAsync(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Person.cs"), methodName: "Person",
            parameters: new[] { new ChangeSignatureParameterInput(OriginalIndex: 0, Type: "int") }));

        ErrorAssert.Is(result, FailureCode.InvalidArgument);
        Assert.That(workspace.ReadText("Person.cs"), Is.EqualTo(source));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task UnnamedEntryRestatingCurrentType_OnPrimaryConstructor_Applies()
    {
        using var workspace = InMemoryWorkspace.Create(("Person.cs", Lines("public record Person(string Name, int Age)", "{", "}")));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Person.cs"), methodName: "Person",
            parameters: new[] { new ChangeSignatureParameterInput(OriginalIndex: 1, Type: "int"), new ChangeSignatureParameterInput(OriginalIndex: 0, Type: "string") });

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(await CompilationErrorIdsAsync(workspace), Is.Empty);
        Assert.That(workspace.ReadText("Person.cs"), Is.EqualTo(Lines("public record Person(int Age, string Name)", "{", "}")));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task RenameOnly_KeepWrapper_IsRefused()
    {
        using var workspace = InMemoryWorkspace.Create(("Calc.cs", TwoParameterCalc));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await ServiceError.ExpectAsync(() => tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Calc.cs"), methodName: "Add",
            parameters: new[] { new ChangeSignatureParameterInput(OriginalIndex: 0, Name: "x"), new ChangeSignatureParameterInput(OriginalIndex: 1) },
            oldSignature: ChangeSignatureOldSignature.keepAsDeprecatedWrapper));

        ErrorAssert.Is(result, FailureCode.TargetIneligible);
        Assert.That(workspace.ReadText("Calc.cs"), Is.EqualTo(TwoParameterCalc));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task PrimaryConstructorAndRecord_Rename()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Person.cs", Lines("public record Person(string Name)", "{", "    public string Greet() => Name;", "}")),
            ("Caller.cs", Lines("public class Caller", "{", "    public Person Make() => new Person(Name: \"x\");", "}")));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Person.cs"), methodName: "Person",
            parameters: new[] { new ChangeSignatureParameterInput(OriginalIndex: 0, Name: "FullName") });

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(await CompilationErrorIdsAsync(workspace), Is.Empty);
        Assert.That(await SourceMemberNamesAsync(workspace, "FullName"), Is.EqualTo(new[] { "Person.FullName" }));
        Assert.That(await SourceMemberNamesAsync(workspace, "Name"), Is.Empty);
        Assert.That(workspace.ReadText("Person.cs"), Is.EqualTo(Lines("public record Person(string FullName)", "{", "    public string Greet() => FullName;", "}")));
        Assert.That(workspace.ReadText("Caller.cs"), Is.EqualTo(Lines("public class Caller", "{", "    public Person Make() => new Person(FullName: \"x\");", "}")));
    }

    [Test]
    [Category("AdvancedRefactoringTools")] // sentinel:auto-category
    [Category("ChangeSignatureParameterInput")] // sentinel:auto-category
    public async Task OverloadSelectedBySignature_Rename()
    {
        using var workspace = InMemoryWorkspace.Create(
            ("Worker.cs", Lines("public class Worker", "{", "    public void Run(string text) { }", "    public void Run(int count) { }", "}")));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await tools.ChangeSignatureTool(reason: "test message", filePath: workspace.PathOf("Worker.cs"), methodName: "Run(string)",
            parameters: new[] { new ChangeSignatureParameterInput(OriginalIndex: 0, Name: "message") });

        Assert.That(ServiceError.IsError(result), Is.False);
        Assert.That(await CompilationErrorIdsAsync(workspace), Is.Empty);
        Assert.That(await SignaturesOfAsync(workspace, "Worker", "Run"), Is.EqualTo(new[] { "Run(int count)", "Run(string message)" }));
    }

    // Compiler error ids across the in-memory solution; a rename that leaves a dangling reference shows up here.
    private static async Task<List<string>> CompilationErrorIdsAsync(InMemoryWorkspace workspace)
    {
        var ids = new List<string>();
        foreach (var project in workspace.Manager.CurrentSolution!.Projects)
        {
            var compilation = await project.GetCompilationAsync();
            ids.AddRange(compilation!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Id));
        }

        return ids;
    }

    // Source members with the given name, bound by the compiler (metadata members excluded).
    private static async Task<List<ISymbol>> SourceMembersNamedAsync(InMemoryWorkspace workspace, string name)
    {
        var symbols = new List<ISymbol>();
        foreach (var project in workspace.Manager.CurrentSolution!.Projects)
        {
            var compilation = await project.GetCompilationAsync();
            symbols.AddRange(compilation!.GetSymbolsWithName(n => n == name, SymbolFilter.Member)
                .Where(s => s.Locations.Any(l => l.IsInSource)));
        }

        return symbols;
    }

    private static async Task<string[]> SourceMemberNamesAsync(InMemoryWorkspace workspace, string name)
    {
        var symbols = await SourceMembersNamedAsync(workspace, name);
        return symbols.Select(s => s.ContainingType.Name + "." + s.Name).OrderBy(s => s, StringComparer.Ordinal).ToArray();
    }

    // Bound method signatures of one containing type, e.g. "Run(int count)".
    private static async Task<string[]> SignaturesOfAsync(InMemoryWorkspace workspace, string containingType, string methodName)
    {
        var symbols = await SourceMembersNamedAsync(workspace, methodName);
        return symbols.OfType<IMethodSymbol>()
            .Where(m => m.ContainingType.Name == containingType)
            .Select(m => m.Name + "(" + string.Join(", ", m.Parameters.Select(p => p.Type.ToDisplayString() + " " + p.Name)) + ")")
            .OrderBy(s => s, StringComparer.Ordinal)
            .ToArray();
    }
}
