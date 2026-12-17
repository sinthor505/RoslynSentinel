using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.EditValidation;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>ChangeSignatureCallBindingCheck with several changed declarations (a member and its overrides and interface declaration).</summary>
[TestFixture]
[Category("ChangeSignatureCallBinding")]
public class ChangeSignatureCallBindingCheckHierarchyTests
{
    private const string Eol = "\r\n";

    private static string Lines(params string[] lines) => string.Join(Eol, lines) + Eol;

    private static (string Name, string Content)[] Hierarchy(string parameters, string arguments, string forwarded) => new[]
    {
        ("IRun.cs", Lines("namespace Example;", "", "public interface IRun", "{", $"    void Run({parameters});", "}")),
        ("Base.cs", Lines("namespace Example;", "", "public class Base : IRun", "{", $"    public virtual void Run({parameters}) {{ }}", "}")),
        ("Derived.cs", Lines("namespace Example;", "", "public class Derived : Base", "{", $"    public override void Run({parameters}) {{ base.Run({forwarded}); }}", "}")),
        ("Caller.cs", Lines("namespace Example;", "", "public class Caller", "{", "    public void Use(IRun i, Base b, Derived d)", "    {", $"        i.Run({arguments});", $"        b.Run({arguments});", $"        d.Run({arguments});", "    }", "}")),
    };

    [Test]
    public async Task TypeReorder_OverrideCalls_AreNotDiscrepancies()
    {
        using var workspace = InMemoryWorkspace.Create(Hierarchy("int a, string b", "1, \"x\"", "a, b"));
        var original = workspace.Manager.CurrentSolution!;
        var trial = original;
        foreach (var (name, content) in Hierarchy("string b, int a", "\"x\", 1", "b, a"))
        {
            var documentId = original.GetDocumentIdsWithFilePath(workspace.PathOf(name)).Single();
            trial = trial.WithDocumentText(documentId, SourceText.From(content));
        }

        var newParameterList = SyntaxFactory.ParseParameterList("(string b, int a)");
        var changed = new List<ChangedDeclaration>();
        foreach (var name in new[] { "IRun.cs", "Base.cs", "Derived.cs" })
        {
            var path = workspace.PathOf(name);
            var document = original.GetDocument(original.GetDocumentIdsWithFilePath(path).Single())!;
            var root = await document.GetSyntaxRootAsync();
            var model = await document.GetSemanticModelAsync();
            var declaration = root!.DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
            changed.Add(new ChangedDeclaration((IMethodSymbol)model!.GetDeclaredSymbol(declaration)!, newParameterList, path));
        }

        var result = await ChangeSignatureCallBindingCheck.CheckAsync(original, trial, changed, "Run", false, Array.Empty<(string FilePath, int Line)>(), Array.Empty<(string FilePath, int Line)>());

        Assert.That(result.Status, Is.EqualTo(CallBindingCheckStatus.Clean), result.FailureReason);
    }
}
