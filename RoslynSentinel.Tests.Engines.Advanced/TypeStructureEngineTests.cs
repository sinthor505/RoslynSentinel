using System.Text.Json;

using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.MemberMove;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("TypeStructureEngine")] // sentinel:auto-category
public class TypeStructureEngineTests
{
    private const string Eol = "\r\n";

    private const string SnippetMissSource = """
        public class Holder
        {
            public void Run()
            {
                var x = 1;
                System.Console.WriteLine(x);
            }
        }
        """;

    private IWorkspaceManager _workspaceManager = null!;
    private TypeStructureEngine _engine = null!;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = Support.Advanced.TestEnginesAdvanced.TypeStructureEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    [Test]
    public async Task WrapInTryCatch_SnippetMatchesNothing_ThrowsNotFound()
    {
        SetSource(SnippetMissSource, "WrapTryCatchMiss.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _engine.WrapInTryCatchAsync("WrapTryCatchMiss.cs", "no such text anywhere", null, null));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task WrapInRegion_SnippetMatchesNothing_ThrowsNotFound()
    {
        SetSource(SnippetMissSource, "WrapRegionMiss.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _engine.WrapInRegionAsync("WrapRegionMiss.cs", "no such text anywhere", null, null, "R"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task UpdateXmlDocs_NoDocComment_GeneratesDocCommentTrivia()
    {
        SetSource("class C\r\n{\r\n    // keep\r\n    int Add(int a, int b) => a + b;\r\n}\r\n");

        var result = await _engine.UpdateXmlDocsFromSignatureAsync("Test.cs", "Add");

        Assert.That(ParamNames(result.UpdatedText!), Is.EqualTo(new[] { "a", "b" }));
        Assert.That(CSharpSyntaxTree.ParseText(result.UpdatedText!).GetDiagnostics(), Is.Empty);
    }

    [Test]
    public async Task UpdateXmlDocs_StaleAndMissingParams_RewritesDocCommentLines()
    {
        SetSource("class C\r\n{\r\n    /// <summary>Adds.</summary>\r\n    /// <param name=\"old\">Gone.</param>\r\n    int Add(int a) => a;\r\n}\r\n");

        var result = await _engine.UpdateXmlDocsFromSignatureAsync("Test.cs", "Add");

        Assert.That(ParamNames(result.UpdatedText!), Is.EqualTo(new[] { "a" }));
        Assert.That(CSharpSyntaxTree.ParseText(result.UpdatedText!).GetDiagnostics(), Is.Empty);
    }

    [TestCase(true, ResultStatus.Success)]
    [TestCase(false, ResultStatus.AlreadyInState)]
    public void FormatPreviewResult_ChangedMapsToSuccessOrAlreadyInState_AndSerializationHasNoStatusFields(bool changed, ResultStatus expected)
    {
        IOperationResult result = new FormatPreviewResult(changed, 0, []);

        Assert.That(result.IsError, Is.False);
        Assert.That(result.Status, Is.EqualTo(expected));

        using JsonDocument doc = JsonDocument.Parse(JsonSerializer.Serialize((FormatPreviewResult)result));
        string[] rootProperties = doc.RootElement.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.That(rootProperties, Does.Not.Contain("IsError"));
        Assert.That(rootProperties, Does.Not.Contain("Status"));
        Assert.That(rootProperties, Does.Not.Contain("Code"));
        Assert.That(rootProperties, Does.Not.Contain("Message"));
    }

    [Test]
    public async Task MoveType_NestedDelegate_IsNotSelectableSoTheDelegateRefusalDoesNotOfferItAsync()
    {
        var files = new (string Name, string Content)[]
        {
            ("Source.cs", Lines("namespace Example;", "", "public class Source", "{", "    public delegate int Op(int x);", "    internal static int Twice(int v) => v * 2;", "}")),
        };
        using var workspace = InMemoryWorkspace.Create(files);
        var refactoring = Support.Advanced.TestEnginesAdvanced.TypeStructureEngine(workspace.Manager);

        DocumentChangeSet? changes = null;
        NotFoundException? notFound = null;
        try
        {
            changes = await refactoring.MoveTypeToFileAsync(workspace.PathOf("Source.cs"), "Op");
        }
        catch (NotFoundException ex)
        {
            notFound = ex;
        }

        Assert.That(notFound != null || changes!.Count == 0, Is.True, "MoveType neither selects nor moves a delegate declaration");
        foreach (var (name, content) in files)
        {
            Assert.That(workspace.ReadText(name), Is.EqualTo(content), $"{name} must be unchanged after a refused move");
        }

        // The refusal for a delegate entry in MoveMember names no MoveType call; it is a TargetIneligible row naming the declaration line.
        var engine = Support.Basic.TestTools.ToolContainer(workspace.Manager).GetRequiredService<MemberMoveEngine>();
        var error = await Assert.ThrowsAsync<TargetIneligibleException>(async () => await engine.MoveMemberAsync(workspace.PathOf("Source.cs"), "Source", ["Op", "Twice"], "Helpers", workspace.PathOf("Helpers.cs"), CancellationToken.None));
        Assert.That(error!.StructuredDetail!.Cast<MoveMemberBlockedSite>().Single().Line, Is.EqualTo(5));
    }

    private static string Lines(params string[] lines) => string.Join(Eol, lines) + Eol;

    private static List<string> ParamNames(string source)
    {
        var method = CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Single();
        return method.GetLeadingTrivia()
            .Select(t => t.GetStructure())
            .OfType<DocumentationCommentTriviaSyntax>()
            .SelectMany(d => d.DescendantNodes().OfType<XmlNameAttributeSyntax>())
            .Select(a => a.Identifier.Identifier.Text)
            .ToList();
    }

    [Test]
    public async Task ExtractInterface_TwoClassesNamedServiceInDifferentNamespaces_ThrowsAmbiguousMatch()
    {
        SetSource(@"
namespace A
{
    public class Service
    {
        public void Run() { }
    }
}

namespace B
{
    public class Service
    {
        public void Stop() { }
    }
}", "Test.cs");

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(
            async () => await _engine.ExtractInterfaceAsync("Test.cs", "Service", "IService"));

        Assert.That(ex!.Message, Does.Contain("Service"));
        Assert.That(ex.Message, Does.Contain("matches 2 declarations"));
    }

    // ══════════════════════════════════════════════════════════════
    // WrapInTryCatchAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task WrapInTryCatch_WrapsSingleStatement()
    {
        SetSource(@"
public class Processor
{
    public void Process()
    {
        DoWork();
    }
}
", "Processor.cs");

        var result = await _engine.WrapInTryCatchAsync("Processor.cs", 6, 6);

        Assert.That(result.UpdatedText, Does.Contain("try"));
        Assert.That(result.UpdatedText, Does.Contain("catch"));
        Assert.That(result.UpdatedText, Does.Contain("DoWork()"));
    }

    [Test]
    public async Task WrapInTryCatch_WrapsMultipleStatements()
    {
        SetSource(@"
public class Processor
{
    public void Process()
    {
        var a = 1;
        var b = 2;
        var c = a + b;
    }
}
", "Processor.cs");

        var result = await _engine.WrapInTryCatchAsync("Processor.cs", 6, 8);

        Assert.That(result.UpdatedText, Does.Contain("try"));
        Assert.That(result.UpdatedText, Does.Contain("var a = 1"));
        Assert.That(result.UpdatedText, Does.Contain("var b = 2"));
        Assert.That(result.UpdatedText, Does.Contain("var c = a + b"));
    }

    [Test]
    public async Task WrapInTryCatch_WithCustomCatchBody()
    {
        SetSource(@"
public class Handler
{
    public void Handle()
    {
        Execute();
    }
}
", "Handler.cs");

        var result = await _engine.WrapInTryCatchAsync("Handler.cs", 6, 6,
            exceptionType: "InvalidOperationException",
            catchVariableName: "ioe",
            catchBody: "Console.WriteLine(ioe.Message);");

        Assert.That(result.UpdatedText, Does.Contain("InvalidOperationException"));
        Assert.That(result.UpdatedText, Does.Contain("ioe"));
        Assert.That(result.UpdatedText, Does.Contain("Console.WriteLine"));
    }

    // ══════════════════════════════════════════════════════════════
    // WrapInRegionAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task WrapInRegion_InsertsRegionDirectives()
    {
        SetSource(@"
public class MyClass
{
    public void MethodA() { }
    public void MethodB() { }
}
", "MyClass.cs");

        var result = await _engine.WrapInRegionAsync("MyClass.cs", 4, 5, "Public Methods");

        Assert.That(result.UpdatedText, Does.Contain("#region Public Methods"));
        Assert.That(result.UpdatedText, Does.Contain("#endregion"));
        Assert.That(result.UpdatedText, Does.Contain("MethodA"));
        Assert.That(result.UpdatedText, Does.Contain("MethodB"));
    }

    [Test]
    public async Task WrapInRegion_RegionAppearsInCorrectOrder()
    {
        SetSource(@"
public class MyClass
{
    private int _x;
    public void Run() { }
}
", "MyClass.cs");

        var result = await _engine.WrapInRegionAsync("MyClass.cs", 5, 5, "Methods");

        var regionIdx = result.UpdatedText.IndexOf("#region Methods", StringComparison.Ordinal);
        var runIdx = result.UpdatedText.IndexOf("public void Run()", StringComparison.Ordinal);
        var endRegionIdx = result.UpdatedText.IndexOf("#endregion", StringComparison.Ordinal);

        Assert.That(regionIdx, Is.LessThan(runIdx), "#region should precede the method.");
        Assert.That(runIdx, Is.LessThan(endRegionIdx), "#endregion should follow the method.");
    }

    [Test]
    public async Task WrapInTryCatch_MissingFile_ThrowsNotFound()
    {
        SetSource(@"
namespace N;
public class Holder { }
", "Holder.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _engine.WrapInTryCatchAsync("Missing.cs", 1, 1));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task WrapInRegion_MissingFile_ThrowsNotFound()
    {
        SetSource(@"
namespace N;
public class Holder { }
", "Holder.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _engine.WrapInRegionAsync("Missing.cs", 1, 1, "MyRegion"));

        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    // ──────────────────────────────────────────────────────────────────────────
    // FormatDocumentPreview
    // ──────────────────────────────────────────────────────────────────────────

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    [Category("FormatPreviewResult")] // sentinel:auto-category
    public async Task FormatDocumentPreview_UnformattedFile_ReturnsHunks()
    {
        // Deliberately messy indentation
        SetSource(
"public class Messy{\npublic int X{get;set;}\npublic int Y{get;set;}\n}");

        var preview = await _engine.FormatDocumentPreviewAsync("Test.cs");

        Assert.That(preview.Changed, Is.True, "Poorly-formatted file should show as changed");
        Assert.That(preview.Hunks, Is.Not.Empty, "There should be at least one hunk");
    }

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    [Category("FormatPreviewResult")] // sentinel:auto-category
    public async Task FormatDocumentPreview_AlreadyFormatted_ReturnsNoChanges()
    {
        SetSource("""
            public class Clean
            {
                public int X { get; set; }
            }
            """);

        var preview = await _engine.FormatDocumentPreviewAsync("Test.cs");

        // The formatter may or may not consider this already perfect, but at minimum it should not throw
        Assert.That(preview.Hunks.Count(), Is.Zero, "Already-formatted file must produce no hunks");
    }
}
