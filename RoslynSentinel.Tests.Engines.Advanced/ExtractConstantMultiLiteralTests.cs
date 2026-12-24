using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;

#pragma warning disable CS8618
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Advanced;

// ExtractConstantSafeAsync when the snippet node holds several literals, and when the file holds two same-named types.
[TestFixture]
[Category("MsToolAugmentEngine")]
public class ExtractConstantMultiLiteralTests
{
    private IWorkspaceManager _workspaceManager;
    private CodeAugmentEngine _engine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadOnly();
        _engine = Support.Advanced.TestEnginesAdvanced.CodeAugmentEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private static string MakeTempFile() =>
        Path.Combine(Path.GetTempPath(), $"rse_multilit_{Guid.NewGuid():N}.cs");

    private static void SafeDelete(string path)
    {
        try { if (File.Exists(path)) { File.Delete(path); } } catch { /* ignore */ }
    }

    private static CompilationUnitSyntax Parse(string content) =>
        CSharpSyntaxTree.ParseText(content).GetCompilationUnitRoot();

    private static TypeDeclarationSyntax GenericBox(CompilationUnitSyntax root) =>
        root.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(t => t.Identifier.ValueText == "Box" && t.TypeParameterList is not null);

    private static TypeDeclarationSyntax PlainBox(CompilationUnitSyntax root) =>
        root.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(t => t.Identifier.ValueText == "Box" && t.TypeParameterList is null);

    private static bool DeclaresConst(TypeDeclarationSyntax type, string name) =>
        type.Members.OfType<FieldDeclarationSyntax>().Any(f =>
            f.Modifiers.Any(m => m.ValueText == "const")
            && f.Declaration.Variables.Any(v => v.Identifier.ValueText == name));

    [Test]
    public async Task ExtractConstant_SnippetWithTwoDistinctLiterals_IsAmbiguous()
    {
        var tempFile = MakeTempFile();
        try
        {
            const string source = """
                public class Greeter
                {
                    public void Hello() { System.Console.WriteLine("a" + "b"); }
                }
                """;
            await File.WriteAllTextAsync(tempFile, source);

            var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(
                async () => await _engine.ExtractConstantSafeAsync(
                    tempFile, "System.Console.WriteLine(\"a\" + \"b\");", "Greeting"));

            Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
            Assert.That(ex.Candidates, Has.Count.EqualTo(2));
            Assert.That(await File.ReadAllTextAsync(tempFile), Is.EqualTo(source));
        }
        finally { SafeDelete(tempFile); }
    }

    [Test]
    public async Task ExtractConstant_SnippetWithTwoIdenticalLiterals_ExtractsNormally()
    {
        var tempFile = MakeTempFile();
        try
        {
            const string source = """
                public class Greeter
                {
                    public void Hello() { System.Console.WriteLine("a" + "a"); }
                }
                """;
            await File.WriteAllTextAsync(tempFile, source);

            var result = await _engine.ExtractConstantSafeAsync(
                tempFile, "System.Console.WriteLine(\"a\" + \"a\");", "Greeting");

            Assert.That(result.IsError, Is.False, result.Error);
            Assert.That(result.UpdatedContent, Does.Contain("const string Greeting = \"a\";"));
        }
        finally { SafeDelete(tempFile); }
    }

    [Test]
    public async Task ExtractConstant_LiteralInSecondOfTwoSameNamedTypes_InsertsIntoThatType()
    {
        var tempFile = MakeTempFile();
        try
        {
            const string source = """
                public class Box
                {
                    public string First() => "first";
                }
                public class Box<T>
                {
                    public string Second() => "second";
                }
                """;
            await File.WriteAllTextAsync(tempFile, source);

            var result = await _engine.ExtractConstantSafeAsync(tempFile, "\"second\"", "SecondLabel");

            Assert.That(result.IsError, Is.False, result.Error);
            var root = Parse(result.UpdatedContent!);
            Assert.That(DeclaresConst(GenericBox(root), "SecondLabel"), Is.True,
                "const must be declared in the second type");
            Assert.That(DeclaresConst(PlainBox(root), "SecondLabel"), Is.False,
                "const must not be declared in the first type");
        }
        finally { SafeDelete(tempFile); }
    }
}
