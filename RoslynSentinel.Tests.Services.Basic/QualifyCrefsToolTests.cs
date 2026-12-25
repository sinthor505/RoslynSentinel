using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using System.Text.Json;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Tools.Core.Envelope;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Tests for the QualifyCrefsTool tool (QualifyCrefsTools over QualifyCrefsService) over an in-memory workspace: a dry run plans
/// and diffs without writing, apply rewrites only the files with bare member crefs, a second apply is a no-op, scope
/// validation rejects a missing scopeName and an unknown project or file, project and file scope touch only their target,
/// and containingType limits the rewrite to one type.
/// </summary>
[TestFixture]
public class QualifyCrefsToolTests
{
    private const string QualifyProject = "Qualify";
    private const string OtherProject = "Other";

    private const string AlphaPath = @"C:\fake\Qualify\Alpha.cs";
    private const string GammaPath = @"C:\fake\Other\Gamma.cs";
    private const string CleanPath = @"C:\fake\Qualify\Clean.cs";
    private const string MembersPath = @"C:\fake\Qualify\Members.cs";

    private const string AlphaSource = @"namespace QualifyFixtures
{
    public class Alpha
    {
        public int Count { get; set; }

        /// <summary>Reads <see cref=""Count""/>.</summary>
        public void Use() { }
    }
}
";

    private const string GammaSource = @"namespace QualifyFixtures
{
    public class Gamma
    {
        public int Total { get; set; }

        /// <summary>Adds up <see cref=""Total""/>.</summary>
        public void Sum() { }
    }
}
";

    private const string CleanSource = @"namespace QualifyFixtures
{
    public class Clean
    {
        /// <summary>Plain text with no crefs.</summary>
        public void Noop() { }
    }
}
";

    private const string MembersSource = @"namespace QualifyFixtures
{
    public class Delta
    {
        public int Count { get; set; }

        /// <summary>Reads <see cref=""Count""/>.</summary>
        public void Use() { }
    }

    public class Epsilon
    {
        public int Value { get; set; }

        /// <summary>Reads <see cref=""Value""/>.</summary>
        public void Read() { }
    }
}
";

    private static readonly string[] AllReferencePaths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator);

    private static readonly Lazy<MetadataReference[]> FullReferences = new(
        () => AllReferencePaths.Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray());

    private FakeWorkspaceManager _workspaceManager;
    private QualifyCrefsService _tool;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _tool = new QualifyCrefsService(Support.Basic.TestEngines.ValidationEngine(_workspaceManager), _workspaceManager, NullLogger.Instance, new ValidateAndApplyService(null));
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();

    // One project per distinct project name, in first-seen order. DocumentationMode.Parse is set explicitly: without it
    // the tree does not structure crefs and nothing is found.
    private static Solution BuildSolution(params (string Project, string Path, string Source)[] files)
    {
        var solution = new AdhocWorkspace().CurrentSolution;
        foreach (var group in files.GroupBy(f => f.Project))
        {
            var project = solution
                .AddProject(group.Key, group.Key, LanguageNames.CSharp)
                .WithCompilationOptions(new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary))
                .WithParseOptions(new CSharpParseOptions(documentationMode: DocumentationMode.Parse))
                .AddMetadataReferences(FullReferences.Value);

            foreach (var file in group)
            {
                project = project.AddDocument(Path.GetFileName(file.Path), SourceText.From(file.Source), filePath: file.Path).Project;
            }

            solution = project.Solution;
        }

        return solution;
    }

    private async Task<string> TextAsync(string path) =>
        (await _workspaceManager.GetDocumentTextAsync(path, ReadSource.Committed, CancellationToken.None))!;

    private Task<object> QualifyAsync(
        ScopeLevel scope,
        string? scopeName = null,
        string? containingType = null,
        bool dryRun = true,
        bool returnDiff = false) =>
        _tool.QualifyAsync(
            scope: scope,
            scopeName: scopeName,
            containingType: containingType,
            dryRun: dryRun,
            returnDiff: returnDiff,
            cancellationToken: CancellationToken.None);

    private static QualifyCrefsSummary Summary(object result)
    {
        Assert.That(ServiceError.IsError(result), Is.False);
        return (QualifyCrefsSummary)result;
    }

    private static IEnumerable<IEngineHint> Facts(QualifyCrefsSummary summary) =>
        (summary.OtherData ?? []).Select(item => item.Fact).OfType<IEngineHint>();

    [Test]
    public async Task DryRun_ReturnsPlanAndDiff_WithoutWriting()
    {
        _workspaceManager.SetTestSolution(BuildSolution(
            (QualifyProject, AlphaPath, AlphaSource),
            (QualifyProject, CleanPath, CleanSource)));
        var before = await TextAsync(AlphaPath);

        var summary = Summary(await QualifyAsync(ScopeLevel.solution, returnDiff: true));

        Assert.That(summary.Status, Is.EqualTo("dry_run_ok"));
        Assert.That(summary.DryRun, Is.True);
        Assert.That(summary.ChangeId, Is.Null);
        Assert.That(summary.Qualified, Is.EqualTo(1));

        var apply = Facts(summary).OfType<RetryInputsHint>().Single();
        Assert.That(apply.Set, Is.EquivalentTo(new Dictionary<string, string> { ["dryRun"] = "false" }));
        Assert.That(Facts(summary).OfType<UndoChangeHint>(), Is.Empty, "a dry run has nothing to revert");

        var project = summary.Projects.Single();
        Assert.That(project.Diff, Is.Not.Null.And.Not.Empty);
        Assert.That(project.LineChanges, Is.Not.Null.And.Not.Empty);

        Assert.That(await TextAsync(AlphaPath), Is.EqualTo(before));
        Assert.That(await TextAsync(AlphaPath), Does.Contain("cref=\"Count\""));
    }

    [Test]
    public async Task Apply_RewritesOnlyFilesWithBareCrefs_AndReturnsChangeId()
    {
        _workspaceManager.SetTestSolution(BuildSolution(
            (QualifyProject, AlphaPath, AlphaSource),
            (QualifyProject, CleanPath, CleanSource)));
        var cleanBefore = await TextAsync(CleanPath);

        var summary = Summary(await QualifyAsync(ScopeLevel.solution, dryRun: false));

        Assert.That(summary.Status, Is.EqualTo("applied"));
        Assert.That(summary.DryRun, Is.False);
        Assert.That(summary.ChangeId, Is.Not.Null);
        Assert.That(Facts(summary).OfType<UndoChangeHint>().Single().ChangeId, Is.EqualTo(summary.ChangeId));
        Assert.That(summary.AffectedFiles, Has.Count.EqualTo(1));
        Assert.That(summary.Projects.Single().AffectedFiles, Is.EqualTo(new[] { AlphaPath }));

        var alphaAfter = await TextAsync(AlphaPath);
        Assert.That(alphaAfter, Does.Contain("cref=\"Alpha.Count\""));
        Assert.That(alphaAfter, Does.Not.Contain("cref=\"Count\""));

        Assert.That(await TextAsync(CleanPath), Is.EqualTo(cleanBefore));
    }

    [Test]
    public async Task Apply_SecondRun_ReportsNoChanges()
    {
        _workspaceManager.SetTestSolution(BuildSolution((QualifyProject, AlphaPath, AlphaSource)));
        var original = await TextAsync(AlphaPath);

        var first = Summary(await QualifyAsync(ScopeLevel.solution, dryRun: false));
        Assert.That(first.Status, Is.EqualTo("applied"));
        var afterFirst = await TextAsync(AlphaPath);
        Assert.That(afterFirst, Is.Not.EqualTo(original), "the first apply must have changed the file, or the second run proves nothing");
        Assert.That(afterFirst, Does.Contain("cref=\"Alpha.Count\""));

        var second = Summary(await QualifyAsync(ScopeLevel.solution, dryRun: false));

        Assert.That(second.Status, Is.EqualTo("no_changes"));
        Assert.That(second.ChangeId, Is.Null);
        Assert.That(second.ChangeIds, Is.Empty);
        Assert.That(Facts(second).OfType<RetryInputsHint>().Single().Set["dryRun"], Is.EqualTo("true"));
        Assert.That(await TextAsync(AlphaPath), Is.EqualTo(afterFirst));
    }

    [Test]
    public async Task Apply_PartialWriteInOneProject_SetsPartialWriteOnThatOutcomeOnly()
    {
        _workspaceManager.SetTestSolution(BuildSolution(
            (OtherProject, GammaPath, GammaSource),
            (QualifyProject, AlphaPath, AlphaSource)));

        // Projects run in name order, so only the first apply (Other) leaves a file written behind its failure.
        var failure = new RoslynSentinel.Common.EditApplication.WriteFailure(
            "partial",
            new Dictionary<RoslynSentinel.Common.Paths.FilePathWrapper, string> { [new(MembersPath)] = "io" },
            SucceededFiles: [GammaPath]);
        var applies = 0;
        _workspaceManager.BeforeApply = () =>
        {
            _workspaceManager.ApplyException = ++applies == 1
                ? RoslynSentinel.Common.EditApplication.WriteFailureExceptions.Create(failure, "QualifyCrefs", null)
                : null;
            return Task.CompletedTask;
        };

        var summary = Summary(await QualifyAsync(ScopeLevel.solution, dryRun: false));

        Assert.That(summary.Status, Is.EqualTo("partially_applied"));
        var failed = summary.Projects.Single(p => p.Project == OtherProject);
        Assert.That(failed.IsError, Is.True);
        Assert.That(failed.PartialWrite, Does.Contain(GammaPath), "the member names the file left changed");
        var applied = summary.Projects.Single(p => p.Project == QualifyProject);
        Assert.That(applied.IsError, Is.False);
        Assert.That(applied.PartialWrite, Is.Null);
    }

    [Test]
    public async Task Scope_ProjectWithNoDocuments_ReportsNoChangesNotAnError()
    {
        // A project with no documents is valid input: the scope resolves to nothing to qualify.
        _workspaceManager.SetTestSolution(new AdhocWorkspace().CurrentSolution
            .AddProject("Empty", "Empty", LanguageNames.CSharp).Solution);

        var summary = Summary(await QualifyAsync(ScopeLevel.solution, dryRun: false));

        Assert.That(summary.Status, Is.EqualTo("no_changes"));
        Assert.That(summary.ChangeId, Is.Null);
        Assert.That(summary.ChangeIds, Is.Empty);
        Assert.That(summary.Projects, Is.Empty);
    }

    [TestCase(ScopeLevel.file)]
    [TestCase(ScopeLevel.project)]
    public async Task ScopeFileOrProject_WithoutScopeName_ReturnsInvalidArgument(ScopeLevel scope)
    {
        _workspaceManager.SetTestSolution(BuildSolution((QualifyProject, AlphaPath, AlphaSource)));
        var before = await TextAsync(AlphaPath);

        var error = await ServiceError.ExpectAsync(() => QualifyAsync(scope, dryRun: false));

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(error.Message, Does.Contain("scopeName is required"));
        var retry = error.Facts.OfType<RetryInputsHint>().Single();
        Assert.That(
            retry.Set,
            Is.EquivalentTo(new Dictionary<string, string> { ["scope"] = nameof(ScopeLevel.solution), ["dryRun"] = "true" }),
            "a refused apply must not be retried as an unreviewed solution-wide write");
        Assert.That(await TextAsync(AlphaPath), Is.EqualTo(before));
    }

    [Test]
    public async Task ScopeProject_WithProjectName_RewritesOnlyThatProject()
    {
        _workspaceManager.SetTestSolution(BuildSolution(
            (QualifyProject, AlphaPath, AlphaSource),
            (OtherProject, GammaPath, GammaSource)));
        var gammaBefore = await TextAsync(GammaPath);

        var summary = Summary(await QualifyAsync(ScopeLevel.project, scopeName: QualifyProject, dryRun: false));

        Assert.That(summary.Status, Is.EqualTo("applied"));
        Assert.That(summary.Projects.Select(p => p.Project), Is.EqualTo(new[] { QualifyProject }));
        Assert.That(await TextAsync(AlphaPath), Does.Contain("cref=\"Alpha.Count\""));
        Assert.That(await TextAsync(GammaPath), Is.EqualTo(gammaBefore));
        Assert.That(await TextAsync(GammaPath), Does.Contain("cref=\"Total\""));
    }

    [Test]
    public async Task ScopeProject_UnknownProjectName_ReturnsNotFound()
    {
        _workspaceManager.SetTestSolution(BuildSolution((QualifyProject, AlphaPath, AlphaSource)));
        var before = await TextAsync(AlphaPath);

        var error = await ServiceError.ExpectAsync(() => QualifyAsync(ScopeLevel.project, scopeName: "NoSuchProject", dryRun: false));

        // Observed: the lookup throws for an unknown project before the impl's own zero-match branch, so the mapper returns NotFound.
        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(error.Message, Does.Contain("NoSuchProject"));
        Assert.That(await TextAsync(AlphaPath), Is.EqualTo(before));
    }

    [Test]
    public async Task ScopeFile_UnknownFilePath_ReturnsNotFound()
    {
        _workspaceManager.SetTestSolution(BuildSolution((QualifyProject, AlphaPath, AlphaSource)));
        var before = await TextAsync(AlphaPath);

        var error = await ServiceError.ExpectAsync(() => QualifyAsync(ScopeLevel.file, scopeName: @"C:\fake\Qualify\NoSuchFile.cs", dryRun: false));

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(error.Message, Does.Contain("NoSuchFile.cs"));
        Assert.That(await TextAsync(AlphaPath), Is.EqualTo(before));
    }

    [Test]
    public async Task FileScope_RewritesOnlyTheNamedFile()
    {
        _workspaceManager.SetTestSolution(BuildSolution(
            (QualifyProject, AlphaPath, AlphaSource),
            (QualifyProject, GammaPath, GammaSource)));
        var gammaBefore = await TextAsync(GammaPath);

        var summary = Summary(await QualifyAsync(ScopeLevel.file, scopeName: AlphaPath, dryRun: false));

        Assert.That(summary.Status, Is.EqualTo("applied"));
        Assert.That(summary.Projects.Single().AffectedFiles, Is.EqualTo(new[] { AlphaPath }));
        Assert.That(await TextAsync(AlphaPath), Does.Contain("cref=\"Alpha.Count\""));
        Assert.That(await TextAsync(GammaPath), Is.EqualTo(gammaBefore));
        Assert.That(await TextAsync(GammaPath), Does.Contain("cref=\"Total\""));
    }

    [Test]
    public async Task FileScope_BareFileName_ResolvesAndCarriesFileResolvedFinding()
    {
        _workspaceManager.SetTestSolution(BuildSolution(
            (QualifyProject, AlphaPath, AlphaSource),
            (QualifyProject, GammaPath, GammaSource)));
        var gammaBefore = await TextAsync(GammaPath);

        var summary = Summary(await QualifyAsync(ScopeLevel.file, scopeName: "Alpha.cs", dryRun: false));

        Assert.That(summary.Status, Is.EqualTo("applied"));
        var root = JsonDocument.Parse(JsonSerializer.Serialize(summary, new JsonSerializerOptions(JsonSerializerDefaults.Web))).RootElement;
        Assert.That(root.TryGetProperty("otherData", out var otherData), Is.True);
        var sources = otherData.EnumerateArray().Select(item => item.GetProperty("source").GetString()).ToList();
        Assert.That(sources, Does.Contain("FileResolved"));
        Assert.That(await TextAsync(AlphaPath), Does.Contain("cref=\"Alpha.Count\""));
        Assert.That(await TextAsync(GammaPath), Is.EqualTo(gammaBefore));
    }

    [Test]
    public async Task ContainingType_QualifiesOnlyMembersOfThatType()
    {
        _workspaceManager.SetTestSolution(BuildSolution((QualifyProject, MembersPath, MembersSource)));

        var summary = Summary(await QualifyAsync(
            ScopeLevel.file, scopeName: MembersPath, containingType: "Delta", dryRun: false));

        Assert.That(summary.Status, Is.EqualTo("applied"));
        var text = await TextAsync(MembersPath);
        Assert.That(text, Does.Contain("cref=\"Delta.Count\""));
        Assert.That(text, Does.Not.Contain("cref=\"Count\""));
        Assert.That(text, Does.Contain("cref=\"Value\""));
        Assert.That(text, Does.Not.Contain("cref=\"Epsilon.Value\""));
    }

    [Test]
    public async Task Apply_OneProjectFailsOneNeedsNoChange_IsPartialSuccessNotError()
    {
        _workspaceManager.SetTestSolution(BuildSolution(
            (QualifyProject, AlphaPath, AlphaSource),
            (OtherProject, CleanPath, CleanSource)));
        // Only a project with edits reaches the write, so only that one fails.
        _workspaceManager.ApplyException = new SessionHaltedException("halted for this test");

        var result = await QualifyAsync(ScopeLevel.solution, dryRun: false);

        var summary = Summary(result);
        Assert.That(summary.Status, Is.EqualTo("partially_applied"));
        Assert.That(((IOperationResult)summary).Status, Is.EqualTo(ResultStatus.PartialSuccess));
        var projects = summary.Projects.ToDictionary(p => p.Project);
        Assert.That(projects[OtherProject].Status, Is.EqualTo("no_changes"));
        Assert.That(projects[QualifyProject].Status, Is.EqualTo("failed"));
        Assert.That(projects[QualifyProject].ErrorCode, Is.EqualTo(FailureCode.SessionHalted));
    }

    [Test]
    public async Task Apply_EveryProjectFails_IsErrorWithTheFailureCode()
    {
        _workspaceManager.SetTestSolution(BuildSolution(
            (QualifyProject, AlphaPath, AlphaSource),
            (OtherProject, GammaPath, GammaSource)));
        _workspaceManager.ApplyException = new SessionHaltedException("halted for this test");

        var error = await ServiceError.ExpectAsync(() => QualifyAsync(ScopeLevel.solution, dryRun: false));

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.SessionHalted));
    }
}
