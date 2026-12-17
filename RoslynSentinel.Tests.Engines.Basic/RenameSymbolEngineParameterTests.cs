using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>The engine rename of parameters and locals: counterpart toggle, residual scope, parameter kinds and the missing handle.</summary>
[TestFixture]
[Category("RenameSymbol")]
public class RenameSymbolEngineParameterTests
{
    private const string FileName = "Sample.cs";

    [Test]
    public async Task CounterpartsOff_RenamesOnlyTheChosenSide()
    {
        const string source = @"
public interface IRunner
{
    void Run(int value);
}

public class Runner : IRunner
{
    public void Run(int value) { }
}
";
        using var workspace = InMemoryWorkspace.Create((FileName, source));

        var (result, updated) = await RenameAsync(workspace, ParameterOf("Runner", "Run"), "amount");

        var compilation = await updated.Project.GetCompilationAsync();
        Assert.That(ParameterName(compilation!, "Runner", "Run"), Is.EqualTo("amount"));
        Assert.That(ParameterName(compilation!, "IRunner", "Run"), Is.EqualTo("value"));
        Assert.That(result.Counterparts, Is.Empty);
    }

    [Test]
    public async Task LocalRename_ResidualScanStaysInMember()
    {
        const string source = @"
public class Counter
{
    public int First()
    {
        // count is kept here
        var count = 1;
        return count;
    }

    public int Second()
    {
        // count is mentioned here too
        return 0;
    }
}
";
        using var workspace = InMemoryWorkspace.Create((FileName, source));

        var (result, updated) = await RenameAsync(
            workspace,
            (root, model) => model.GetDeclaredSymbol(root.DescendantNodes().OfType<VariableDeclaratorSyntax>().Single(v => v.Identifier.ValueText == "count"))!,
            "total");

        var root = await updated.GetSyntaxRootAsync();
        var member = root!.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == "First");
        var span = member.GetLocation().GetLineSpan();
        Assert.That(result.ResidualMentions, Has.Count.EqualTo(1));
        Assert.That(
            result.ResidualMentions!.Select(m => m.LineNumber),
            Is.All.InRange(span.StartLinePosition.Line + 1, span.EndLinePosition.Line + 1));
    }

    [Test]
    public async Task ParameterRename_OmitsOtherSymbolCodeHits()
    {
        const string source = @"
public class C
{
    public int First(int value) => value;

    // value is mentioned here
    public int Second(int value) => value;
}
";
        using var workspace = InMemoryWorkspace.Create((FileName, source));

        var (result, _) = await RenameAsync(workspace, ParameterOf("C", "First"), "amount");

        Assert.That(result.ResidualMentions!.Select(m => (m.LineNumber, m.Bucket)), Is.EqualTo(new[] { (6, ResidualBucket.Comment) }));
    }

    [TestCase("public class C { int M(int value) => value; int N() => M(value: 1); }", TestName = "ParameterKinds_Rename(method)")]
    [TestCase("public class C { public int Held; public C(int value) { Held = value; } static C Make() => new C(value: 1); }", TestName = "ParameterKinds_Rename(constructor)")]
    [TestCase("public class C { int M() { int Twice(int value) => value * 2; return Twice(value: 3); } }", TestName = "ParameterKinds_Rename(localFunction)")]
    [TestCase("public class C { System.Func<int, int> M() => (int value) => value + 1; }", TestName = "ParameterKinds_Rename(lambda)")]
    [TestCase("public class C(int value) { public int Held => value; static C Make() => new C(value: 1); }", TestName = "ParameterKinds_Rename(primaryConstructor)")]
    [TestCase("public record R(int value); public class C { static int Make() => new R(value: 1).value; }", TestName = "ParameterKinds_Rename(recordPositional)")]
    public async Task ParameterKinds_Rename(string source)
    {
        using var workspace = InMemoryWorkspace.Create((FileName, source));

        var (_, updated) = await RenameAsync(
            workspace,
            (root, model) => model.GetDeclaredSymbol(root.DescendantNodes().OfType<ParameterSyntax>().Single(p => p.Identifier.ValueText == "value"))!,
            "amount");

        var compilation = await updated.Project.GetCompilationAsync();
        Assert.That(compilation!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
        var root = await updated.GetSyntaxRootAsync();
        var model = await updated.GetSemanticModelAsync();
        Assert.That(root!.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken) && t.ValueText == "value"), Is.Empty);
        var uses = root.DescendantNodes().OfType<IdentifierNameSyntax>().Where(n => n.Identifier.ValueText == "amount").ToList();
        Assert.That(uses, Is.Not.Empty);
        Assert.That(uses.Select(n => model!.GetSymbolInfo(n).Symbol?.Name), Is.All.EqualTo("amount"));
    }

    [Test]
    public async Task CtorParameterRenamedToNeighbourPropertyName_UpdatedHandleNull()
    {
        const string source = @"
public class Person
{
    public string Name { get; }

    public Person(string name)
    {
        Name = name;
    }
}
";
        using var workspace = InMemoryWorkspace.Create((FileName, source));

        var (result, _) = await RenameAsync(
            workspace,
            (root, model) => model.GetDeclaredSymbol(root.DescendantNodes().OfType<ParameterSyntax>().Single())!,
            "Name");

        Assert.That(result.PendingChanges, Has.Count.EqualTo(1));
        Assert.That(result.UpdatedHandle, Is.Null);
    }

    private static Func<SyntaxNode, SemanticModel, ISymbol> ParameterOf(string typeName, string methodName)
        => (_, model) => model.Compilation.GetTypeByMetadataName(typeName)!.GetMembers(methodName).OfType<IMethodSymbol>().Single().Parameters[0];

    private static string ParameterName(Compilation compilation, string typeName, string methodName)
        => compilation.GetTypeByMetadataName(typeName)!.GetMembers(methodName).OfType<IMethodSymbol>().Single().Parameters[0].Name;

    /// <summary>Renames the picked symbol through the engine and returns its result with the document as it would be written.</summary>
    private static async Task<(RenameSymbolResult Result, Document Updated)> RenameAsync(
        InMemoryWorkspace workspace, Func<SyntaxNode, SemanticModel, ISymbol> pick, string newName)
    {
        var solution = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var document = solution.Projects.SelectMany(p => p.Documents).Single(d => d.FilePath!.EndsWith(FileName, StringComparison.Ordinal));
        var symbol = pick((await document.GetSyntaxRootAsync())!, (await document.GetSemanticModelAsync())!);
        var handle = new SymbolHandle(document.Project.Name, symbol.GetDocumentationCommentId() ?? string.Empty);

        var result = await new BasicRefactoringEngine(workspace.Manager).RenameSymbolAsync(handle, symbol, newName);

        Assert.That(result.IsError, Is.False);
        return (result, document.WithText(SourceText.From(result.PendingChanges.Values.Single())));
    }
}
