using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Engines.Core.Resolution;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
public class SignatureNullableMatchingTests
{
    [TestCase("string?", "Run(string)")]
    [TestCase("string", "Run(string?)")]
    [TestCase("Action<string>?", "Run(Action<string>)")]
    [TestCase("Action<string?>", "Run(Action<string>?)")]
    [TestCase("List<Dictionary<string, object?>?>", "Run(List<Dictionary<string, object>>)")]
    [TestCase("string?[]", "Run(string[])")]
    [TestCase("string[]?[]", "Run(string[][])")]
    [TestCase("int[]?", "Run(int[])")]
    [TestCase("List<int?>?", "Run(List<int?>)")]
    [TestCase("(string? A, int B)", "Run((string A, int B))")]
    public void AnnotationOnlyDifference_Selects(string declared, string entry)
    {
        Assert.That(Select(entry, declared), Has.Count.EqualTo(1));
    }

    [TestCase("int?", "Run(int)")]
    [TestCase("int", "Run(int?)")]
    [TestCase("DayOfWeek?", "Run(DayOfWeek)")]
    [TestCase("List<int?>", "Run(List<int>)")]
    [TestCase("int?[]", "Run(int[])")]
    [TestCase("string[]", "Run(string)")]
    public void ValueTypeOrShapeDifference_DoesNotSelect(string declared, string entry)
    {
        Assert.That(Select(entry, declared), Is.Empty);
    }

    [Test]
    public void MatchAsWritten_WinsOverAnnotationOnlyMatch()
    {
        var selected = Select("Run(string)", "string?", "string");

        Assert.That(selected.Select(m => m.ParameterList.Parameters[0].Type!.ToString()), Is.EqualTo(new[] { "string" }));
    }

    // One class per declared parameter type, so the same method name can carry every spelling.
    private static List<MethodDeclarationSyntax> Select(string entry, params string[] parameterTypes)
    {
        var source = "#nullable enable\nusing System;\nusing System.Collections.Generic;\n"
            + string.Concat(parameterTypes.Select((type, i) => $"class C{i} {{ void Run({type} value) {{ }} }}\n"));
        var tree = CSharpSyntaxTree.ParseText(source);
        var compilation = CSharpCompilation.Create(
            "Sample",
            [tree],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var model = compilation.GetSemanticModel(tree);
        var methods = tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().ToList();
        return SignatureEntries.SelectBySignature(methods, entry, m => m, m => model.GetDeclaredSymbol(m) as IMethodSymbol)
            .ToList();
    }
}
