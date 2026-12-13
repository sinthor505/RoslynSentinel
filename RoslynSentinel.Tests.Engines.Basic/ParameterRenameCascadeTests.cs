using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Rename;

using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>A parameter rename reaches the same-position parameter of every related member.</summary>
[TestFixture]
[Category("RenameSymbol")]
public class ParameterRenameCascadeTests
{
    private const string FileName = "Cascade.cs";

    private const string Source = @"
public interface IRunner
{
    void Run(int value);
}

public class ImplicitRunner : IRunner
{
    public void Run(int value) { }
}

public class ExplicitRunner : IRunner
{
    void IRunner.Run(int value) { }
}

public class Base
{
    public virtual void Visit(int value) { }
}

public class Left : Base
{
    public override void Visit(int value) { }

    void Call(Base other)
    {
        other.Visit(value: 1);
        Visit(value: 2);
    }
}

public class Right : Base
{
    public override void Visit(int value) { }
}

public class Equal
{
    public override bool Equals(object obj) => false;

    public override int GetHashCode() => 0;
}
";

    private Solution _solution = null!;

    [SetUp]
    public void Setup()
    {
        _solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(FileName, Source)]);
    }

    private static async Task<IParameterSymbol> ParameterAsync(Solution solution, string typeName, string methodName)
    {
        var compilation = await solution.Projects.Single().GetCompilationAsync();
        var type = compilation!.GetTypeByMetadataName(typeName)!;
        var method = type.GetMembers().OfType<IMethodSymbol>()
            .Single(m => m.Name == methodName || m.Name.EndsWith("." + methodName, StringComparison.Ordinal));
        return method.Parameters[0];
    }

    private static IEnumerable<string> ContainingTypes(IEnumerable<IParameterSymbol> parameters)
        => parameters.Select(p => p.ContainingType.Name);

    [Test]
    public async Task InterfaceParameter_FindsImplementations()
    {
        var parameter = await ParameterAsync(_solution, "IRunner", "Run");

        var counterparts = await ParameterRenameCascade.FindCounterpartsAsync(_solution, parameter, CancellationToken.None);

        Assert.That(ContainingTypes(counterparts), Is.EquivalentTo(new[] { "ImplicitRunner", "ExplicitRunner" }));
    }

    [Test]
    public async Task OverrideParameter_FindsBaseAndSiblingOverrides()
    {
        var parameter = await ParameterAsync(_solution, "Left", "Visit");

        var counterparts = await ParameterRenameCascade.FindCounterpartsAsync(_solution, parameter, CancellationToken.None);

        Assert.That(ContainingTypes(counterparts), Is.EquivalentTo(new[] { "Base", "Right" }));
    }

    [Test]
    public async Task MetadataBase_IsSkipped()
    {
        var parameter = await ParameterAsync(_solution, "Equal", "Equals");

        var result = await ParameterRenameCascade.RenameWithCounterpartsAsync(
            _solution, parameter, "other", new SymbolRenameOptions(), CancellationToken.None);

        // The metadata declaration is nullable-annotated, so its display string carries the "?".
        var objectRow = result.Counterparts.Single(c => c.Member == "object.Equals(object?)");
        Assert.That(objectRow.Outcome, Is.EqualTo(ItemOutcome.Skipped));
        Assert.That(objectRow.FilePath, Is.Null);
        Assert.That(objectRow.Line, Is.Null);
        var renamed = await ParameterAsync(result.Solution, "Equal", "Equals");
        Assert.That(renamed.Name, Is.EqualTo("other"));
    }

    [Test]
    public async Task Cascade_RenamesNamedArgumentsThroughBaseType()
    {
        var parameter = await ParameterAsync(_solution, "Left", "Visit");

        var result = await ParameterRenameCascade.RenameWithCounterpartsAsync(
            _solution, parameter, "amount", new SymbolRenameOptions(), CancellationToken.None);

        var document = result.Solution.Projects.Single().Documents.Single(d => d.Name == FileName);
        var root = await document.GetSyntaxRootAsync();
        var model = await document.GetSemanticModelAsync();
        var bound = root!.DescendantNodes().OfType<ArgumentSyntax>()
            .Where(a => a.NameColon is not null)
            .Select(a => model!.GetSymbolInfo(a.NameColon!.Name).Symbol)
            .ToList();
        Assert.That(bound, Has.Count.EqualTo(2));
        Assert.That(bound.Select(s => s?.Name), Is.All.EqualTo("amount"));
        Assert.That(model!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
        Assert.That(result.Counterparts.Select(c => c.Outcome), Is.EqualTo(new[] { ItemOutcome.Succeeded, ItemOutcome.Succeeded }));
    }
}
