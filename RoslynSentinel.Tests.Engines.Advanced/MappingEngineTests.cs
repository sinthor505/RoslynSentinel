using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;

#pragma warning disable CS8618

using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("MappingEngine")] // sentinel:auto-category
public class MappingEngineTests
{
    private IWorkspaceManager _workspaceManager;
    private MappingEngine _engine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _engine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.MappingEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // ══════════════════════════════════════════════════════════════
    // GenerateMappingAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task GenerateMapping_MatchingProperties_GeneratesMappingMethod()
    {
        SetSource(@"
public class ProductDto
{
    public string Name { get; set; }
    public decimal Price { get; set; }
}

public class ProductEntity
{
    public string Name { get; set; }
    public decimal Price { get; set; }
}", "Models.cs");

        var result = await _engine.GenerateMappingAsync("Models.cs", "ProductDto", "ProductEntity");

        Assert.That(result.UpdatedText, Does.Contain("MapProductDtoToProductEntity"),
            "Mapping method should be named Map{From}To{To}.");
        Assert.That(result.UpdatedText, Does.Contain("dest.Name = source.Name"),
            "Should generate Name property assignment.");
        Assert.That(result.UpdatedText, Does.Contain("dest.Price = source.Price"),
            "Should generate Price property assignment.");
    }

    [Test]
    public async Task GenerateMapping_MethodIsPublicStatic()
    {
        SetSource(@"
public class SourceDto { public string Title { get; set; } }
public class DestEntity { public string Title { get; set; } }
", "Mapping.cs");

        var result = await _engine.GenerateMappingAsync("Mapping.cs", "SourceDto", "DestEntity");

        Assert.That(result.UpdatedText, Does.Contain("public"),
            "Mapping method should be public.");
        Assert.That(result.UpdatedText, Does.Contain("static"),
            "Mapping method should be static.");
    }

    [Test]
    public async Task GenerateMapping_NonMatchingProperties_OnlyMapsMatchingOnes()
    {
        SetSource(@"
public class SourceModel
{
    public string Name { get; set; }
    public string SourceOnlyField { get; set; }
}

public class TargetModel
{
    public string Name { get; set; }
    public string TargetOnlyField { get; set; }
}", "Models.cs");

        var result = await _engine.GenerateMappingAsync("Models.cs", "SourceModel", "TargetModel");

        Assert.That(result.UpdatedText, Does.Contain("dest.Name = source.Name"),
            "Matching property Name should be mapped.");
        Assert.That(result.UpdatedText, Does.Not.Contain("SourceOnlyField"),
            "Source-only field should NOT appear in mapping output.");
        Assert.That(result.UpdatedText, Does.Not.Contain("TargetOnlyField"),
            "Target-only field without a source match should not be assigned.");
    }

    [Test]
    public async Task GenerateMapping_CrLfDocument_GeneratedMethodUsesCrLf()
    {
        // The generated method takes its line ending from the document, not from a fixed default.
        SetSource("public class SourceDto\r\n{\r\n    public string Name { get; set; }\r\n}\r\n\r\npublic class DestEntity\r\n{\r\n    public string Name { get; set; }\r\n}\r\n", "Crlf.cs");

        var result = await _engine.GenerateMappingAsync("Crlf.cs", "SourceDto", "DestEntity");

        Assert.That(result.UpdatedText, Does.Contain("dest.Name = source.Name"));
        Assert.That(result.UpdatedText, Does.Contain("\r\n"), "A multi-line method should be emitted.");
        Assert.That(System.Text.RegularExpressions.Regex.IsMatch(result.UpdatedText, "(?<!\r)\n"), Is.False, "Every line ending must be CRLF.");
    }

    [Test]
    public async Task GenerateMapping_CrOnlyDocument_DoesNotThrow()
    {
        // A legacy CR-only file's dominant EOL is a lone CR, which the former LF-or-CRLF-only whitespace path rejected;
        // the engine must handle it instead of failing.
        SetSource("public class SourceDto\r{\r    public string Name { get; set; }\r}\r\rpublic class DestEntity\r{\r    public string Name { get; set; }\r}\r", "Cr.cs");

        DocumentEditResult? result = null;
        await Assert.DoesNotThrowAsync(async () => result = await _engine.GenerateMappingAsync("Cr.cs", "SourceDto", "DestEntity"));

        Assert.That(result!.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("dest.Name = source.Name"));
    }

    // ══════════════════════════════════════════════════════════════
    // InvertAssignmentsAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    public async Task InvertAssignments_SimpleAssignments_SwapsLeftAndRight()
    {
        // InvertAssignmentsAsync takes (filePath, startLine, endLine)
        // Source content: the assignments are at lines 5-6 (1-indexed)
        SetSource(@"public class Mapper
{
    public void Map(Dto src, Entity dest)
    {
        dest.Name = src.Name;
        dest.Price = src.Price;
    }
}", "Mapper.cs");

        var result = await _engine.InvertAssignmentsAsync("Mapper.cs", 5, 6);

        Assert.That(result.UpdatedText, Does.Contain("src.Name = dest.Name"),
            "Inverted: left and right sides should be swapped for Name.");
        Assert.That(result.UpdatedText, Does.Contain("src.Price = dest.Price"),
            "Inverted: left and right sides should be swapped for Price.");
    }

    [Test]
    public async Task InvertAssignments_SingleLine_InvertsThatLine()
    {
        SetSource(@"public class Syncer
{
    public void Sync(Local local, Remote remote)
    {
        remote.Value = local.Value;
    }
}", "Syncer.cs");

        var result = await _engine.InvertAssignmentsAsync("Syncer.cs", 5, 5);

        Assert.That(result.UpdatedText, Does.Contain("local.Value = remote.Value"),
            "Single assignment should be inverted.");
    }

    [Test]
    public async Task InvertAssignments_NoAssignmentsInRange_ThrowsNotFound()
    {
        SetSource(@"public class NoOp
{
    public int Compute(int a, int b)
    {
        return a + b;
    }
}", "NoOp.cs");

        // Lines 5-5 contain "return a + b;" -> no assignment expressions
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _engine.InvertAssignmentsAsync("NoOp.cs", 5, 5));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task InvertAssignments_SnippetWithoutAssignments_ThrowsNotFound()
    {
        SetSource(@"public class NoOp
{
    public int Compute(int a, int b)
    {
        return a + b;
    }
}", "NoOp.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _engine.InvertAssignmentsAsync("NoOp.cs", "return a + b", null, null));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task InvertAssignments_SnippetMatchesNothing_ThrowsNotFound()
    {
        SetSource(@"public class Syncer
{
    public void Sync(Local local, Remote remote)
    {
        remote.Value = local.Value;
    }
}", "SyncerMiss.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _engine.InvertAssignmentsAsync("SyncerMiss.cs", "no such text anywhere", null, null));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Is.Not.Empty);
    }

    [Test]
    public async Task GenerateMapping_MissingFile_ThrowsNotFound()
    {
        SetSource("public class C { }");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.GenerateMappingAsync("Missing.cs", "SourceDto", "DestEntity"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task InvertAssignments_MissingFile_ThrowsNotFound()
    {
        SetSource("public class C { }");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.InvertAssignmentsAsync("Missing.cs", 5, 6));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task GenerateMapping_SimpleNameMatchesTwoNamespaces_ThrowsAmbiguousMatch()
    {
        SetSource(@"
namespace A { public class Dto { public string Name { get; set; } } }
namespace B { public class Dto { public string Name { get; set; } } }
public class Target { public string Name { get; set; } }
", "Models.cs");

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(() => _engine.GenerateMappingAsync("Models.cs", "Dto", "Target"));

        Assert.That(ex!.Message, Does.Contain("A.Dto").And.Contain("B.Dto"),
            "the ambiguity message must list both candidate display strings");
    }

    [Test]
    public async Task GenerateMapping_FullyQualifiedName_ResolvesDespiteDuplicateSimpleName()
    {
        SetSource(@"
namespace A { public class Dto { public string Name { get; set; } } }
namespace B { public class Dto { public string Name { get; set; } } }
public class Target { public string Name { get; set; } }
", "Models.cs");

        var result = await _engine.GenerateMappingAsync("Models.cs", "A.Dto", "Target");

        Assert.That(result.UpdatedText, Does.Contain("dest.Name = source.Name"),
            "a fully-qualified type name must resolve even when another type shares its simple name");
    }

    [Test]
    public async Task InvertAssignments_SnippetOnNonAssignment_MessageNamesFoundKind()
    {
        SetSource(@"public class NoOp
{
    public int Compute(int a, int b)
    {
        return a + b;
    }
}", "NoOp.cs");

        var ex = await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _engine.InvertAssignmentsAsync("NoOp.cs", "return a + b", null, null));

        Assert.That(ex!.Message, Does.Contain("no assignment expression is there"));
        Assert.That(ex.Message, Does.Contain("ReturnStatement"));
    }
}
