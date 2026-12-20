using System.Collections.Immutable;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// Demonstrates testing an engine against a fake IWorkspaceManager instead of the real
/// PersistentWorkspaceManager - no MSBuildLocator warmup, no real workspace, just an
/// in-memory Solution handed straight to the engine under test.
/// </summary>
[TestFixture]
[Category("DiagnosticEngine")] // sentinel:auto-category
[Category("DiagnosticSummary")] // sentinel:auto-category
public class DiagnosticEngineTests
{
    [Test]
    public async Task GetFileDiagnostics_OnCleanFile_ReturnsNoErrors()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            [("Test.cs", "public class Foo { public void Bar() { } }")]);

        var fake = FakeWorkspaceManager.ReadOnly();
        fake.SetTestSolution(solution);
        var engine = Support.Basic.TestEngines.DiagnosticEngine(fake);

        var result = await engine.GetFileDiagnosticsAsync(new FilePathWrapper("Test.cs"));

        Assert.That(result, Is.Not.Null);
        Assert.That(result.Errors, Is.Zero);
    }

    [Test]
    public async Task GetFileDiagnostics_OnBrokenFile_ReportsError()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            [("Test.cs", "public class Foo { void Bar() { NoSuchMethod(); } }")]);

        var fake = FakeWorkspaceManager.ReadOnly();
        fake.SetTestSolution(solution);
        var engine = Support.Basic.TestEngines.DiagnosticEngine(fake);

        var result = await engine.GetFileDiagnosticsAsync(new FilePathWrapper("Test.cs"));

        Assert.That(result.Errors, Is.GreaterThan(0));
        var cs0103 = result.Details.Single(d => d.Id == "CS0103");
        Assert.That(cs0103.Severity, Is.EqualTo("Error"));
        Assert.That(cs0103.StartLine, Is.EqualTo(1), "the unresolved call is on the file's only line");
    }

    [Test]
    public async Task GetFileDiagnostics_FileWithOneKnownError_ReportsExactlyOneErrorAndNoWarnings()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            [("Test.cs", "public class Foo { void Bar() { NoSuchMethod(); } }")]);

        var fake = FakeWorkspaceManager.ReadOnly();
        fake.SetTestSolution(solution);
        var engine = Support.Basic.TestEngines.DiagnosticEngine(fake);

        var result = await engine.GetFileDiagnosticsAsync(new FilePathWrapper("Test.cs"));

        Assert.That(result.Errors, Is.EqualTo(1));
        Assert.That(result.Warnings, Is.Zero);
        Assert.That(result.Details, Has.Count.EqualTo(1));
        Assert.That(result.Details[0].Severity, Is.EqualTo("Error"));
    }

    [Test]
    public async Task GetFileDiagnostics_WithNoSolutionLoaded_ThrowsSolutionNotLoaded()
    {
        var fake = FakeWorkspaceManager.ReadOnly();
        var engine = Support.Basic.TestEngines.DiagnosticEngine(fake);

        await Assert.ThatAsync(
            () => engine.GetFileDiagnosticsAsync(new FilePathWrapper("Test.cs")),
            Throws.TypeOf<SolutionNotLoadedException>());
    }

    [Test]
    public async Task GetSolutionDiagnostics_MoreErrorFilesThanMaxDetails_ErrorFilePathsListsEveryFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "RoslynSentinelDiagnosticEngineTests");
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(dir, "TestProj.csproj"),
            [
                ("A.cs", "class A { Missing x; }", Path.Combine(dir, "A.cs")),
                ("B.cs", "class B { Missing x; }", Path.Combine(dir, "B.cs")),
                ("C.cs", "class C { Missing x; }", Path.Combine(dir, "C.cs")),
            ]);

        var fake = FakeWorkspaceManager.ReadOnly();
        fake.SetTestSolution(solution);
        var engine = Support.Basic.TestEngines.DiagnosticEngine(fake);

        var result = await engine.GetSolutionDiagnosticsAsync(maxDetails: 1);

        Assert.That(result.Errors, Is.EqualTo(3));
        Assert.That(result.Details.Count, Is.LessThanOrEqualTo(2), "one error row plus the SENTINEL-TRUNCATED row");
        Assert.That(result.ErrorFilePaths, Is.Not.Null);
        Assert.That(result.ErrorFilePaths!.Count, Is.EqualTo(3), "every error file is listed, not just the ones under the cap");
        Assert.That(result.ErrorFilePaths!.All(p => Path.IsPathRooted(p)), Is.True, "last-writer lookup needs absolute paths");
        Assert.That(result.ErrorFilePaths!.Select(p => Path.GetFileName(p)), Is.EquivalentTo(new[] { "A.cs", "B.cs", "C.cs" }));
    }

    [Test]
    public void GetSolutionDiagnostics_ErrorFilePaths_NotSerialized()
    {
        var summary = new DiagnosticSummary(1, 0, [], ErrorFilePaths: ["C:/x.cs"]);

        var json = JsonSerializer.Serialize(summary);

        Assert.That(json.Contains("errorfilepaths", StringComparison.OrdinalIgnoreCase), Is.False, json);
        Assert.That(json.Contains("C:/x.cs", StringComparison.Ordinal), Is.False, json);
    }

    [Test]
    public async Task GetSolutionDiagnostics_NoErrors_ErrorFilePathsEmpty()
    {
        var dir = Path.Combine(Path.GetTempPath(), "RoslynSentinelDiagnosticEngineTests");
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            Path.Combine(dir, "TestProj.csproj"),
            [("Clean.cs", "public class Clean { }", Path.Combine(dir, "Clean.cs"))]);

        var fake = FakeWorkspaceManager.ReadOnly();
        fake.SetTestSolution(solution);
        var engine = Support.Basic.TestEngines.DiagnosticEngine(fake);

        var result = await engine.GetSolutionDiagnosticsAsync();

        Assert.That(result.Errors, Is.Zero);
        Assert.That(result.ErrorFilePaths, Is.Not.Null);
        Assert.That(result.ErrorFilePaths!, Is.Empty);
    }

    [Test]
    public async Task GetFileDiagnostics_WarningWithoutSuppressor_ReportsCS0168()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            [("Test.cs", "public class Foo { void Bar() { int unused; } }")]);

        var fake = FakeWorkspaceManager.ReadOnly();
        fake.SetTestSolution(solution);
        var engine = Support.Basic.TestEngines.DiagnosticEngine(fake);

        var result = await engine.GetFileDiagnosticsAsync(new FilePathWrapper("Test.cs"));

        var cs0168 = result.Details.Single(d => d.Id == "CS0168");
        Assert.That(cs0168.Severity, Is.EqualTo("Warning"));
    }

    [Test]
    public async Task GetFileDiagnostics_WarningSuppressedByAnalyzer_IsOmitted()
    {
        var solution = WithWarningSuppressor(TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            [("Test.cs", "public class Foo { void Bar() { int unused; } }")]));

        var fake = FakeWorkspaceManager.ReadOnly();
        fake.SetTestSolution(solution);
        var engine = Support.Basic.TestEngines.DiagnosticEngine(fake);

        var result = await engine.GetFileDiagnosticsAsync(new FilePathWrapper("Test.cs"));

        Assert.That(result.Details.Any(d => d.Id == "CS0168"), Is.False);
    }

    [Test]
    public async Task GetProjectDiagnostics_WarningSuppressedByAnalyzer_IsOmitted()
    {
        var solution = WithWarningSuppressor(TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            [("Test.cs", "public class Foo { void Bar() { int unused; } }")]));

        var fake = FakeWorkspaceManager.ReadOnly();
        fake.SetTestSolution(solution);
        var engine = Support.Basic.TestEngines.DiagnosticEngine(fake);

        var result = await engine.GetProjectDiagnosticsAsync("TestProj");

        Assert.That(result.Details.Any(d => d.Id == "CS0168"), Is.False);
    }

    [Test]
    public async Task GetSolutionDiagnostics_WarningSuppressedByAnalyzer_IsOmitted()
    {
        var solution = WithWarningSuppressor(TestSolutionBuilder.CreateSolutionWithProject(
            "TestProj",
            [("Test.cs", "public class Foo { void Bar() { int unused; } }")]));

        var fake = FakeWorkspaceManager.ReadOnly();
        fake.SetTestSolution(solution);
        var engine = Support.Basic.TestEngines.DiagnosticEngine(fake);

        var result = await engine.GetSolutionDiagnosticsAsync();

        Assert.That(result.Details.Any(d => d.Id == "CS0168"), Is.False);
    }

    private static Solution WithWarningSuppressor(Solution solution)
    {
        var projectId = solution.Projects.Single().Id;
        return solution.AddAnalyzerReference(projectId,
            new AnalyzerImageReference(ImmutableArray.Create<DiagnosticAnalyzer>(new TestWarningSuppressor())));
    }

#pragma warning disable RS1036, RS1038, RS1041 // Test-only suppressor loaded in-process via AnalyzerImageReference; it is never shipped as a compiler extension.
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    private sealed class TestWarningSuppressor : DiagnosticSuppressor
    {
        private static readonly SuppressionDescriptor Descriptor =
            new("TEST0001", "CS0168", "suppressed by test");

        public override ImmutableArray<SuppressionDescriptor> SupportedSuppressions => ImmutableArray.Create(Descriptor);

        public override void ReportSuppressions(SuppressionAnalysisContext context)
        {
            foreach (var diagnostic in context.ReportedDiagnostics)
            {
                context.ReportSuppression(Suppression.Create(Descriptor, diagnostic));
            }
        }
    }
#pragma warning restore RS1036, RS1038, RS1041
}
