using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

// Tool-level tests for the MoveFile project-edge gate (plan Step 27, rows T27.8-T27.12; D3 toggles, D13 gate, D20 fixture).
// Fixture: a real PersistentWorkspaceManager over a TestSolutionFixture copy of ContosoOrders (ContosoOrders.Tests -> ContosoOrders.Core) plus a THIRD,
// hand-written project, ContosoOrders.Extras (SDK-style csproj, no references, no packages), added to the copied .sln before the solution loads (D20, in-process:
// LoadSolutionAsync loads it like the other two and nothing in this file spawns dotnet). A file moved from Tests to Extras that uses a Core type needs the
// project edge Extras -> Core; a moved type that stays referenced from Tests needs Tests -> Extras. The real-manager rows assert on disk bytes, error codes and finding text.
// The three rows that refuse before any write run on InMemoryEdgeSolution (a FakeWorkspaceManager) instead and assert on the manager's version and documents.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("WholeFileWriteTools")]
public sealed class MoveFileProjectEdgeTests
{
    private const string CoreFolder = "ContosoOrders.Core";
    private const string TestsFolder = "ContosoOrders.Tests";
    private const string ExtrasFolder = "ContosoOrders.Extras";

    private const string ExtrasProjectGuid = "{C3333333-3333-3333-3333-333333333333}";

    // Written as a person would write it (CRLF, no restore, no package reference).
    private const string ExtrasCsproj =
        "<Project Sdk=\"Microsoft.NET.Sdk\">\r\n\r\n  <PropertyGroup>\r\n    <TargetFramework>net10.0</TargetFramework>\r\n    <ImplicitUsings>enable</ImplicitUsings>\r\n    <Nullable>enable</Nullable>\r\n  </PropertyGroup>\r\n\r\n</Project>\r\n";

    // The wire text of the facts the gate reports has no shared constant (only the parameter names do), so these are the stable fragments of the production text.
    private const string ProjectReferenceAddedFragment = "a ProjectReference to 'ContosoOrders.Core'";
    private const string WorkspaceChangedFragment = "the workspace changed during the call";

    // The foreign write must run with no ToolCallContext in this flow, so the fallback flow token decides who holds the lease.
    [SetUp]
    public void ResetCallIdentity() => OperationContext.Set(null);

    [TearDown]
    public void ClearCallIdentity() => OperationContext.Set(null);

    private static async Task<PersistentWorkspaceManager> LoadAsync(TestSolutionFixture fixture)
    {
        var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await manager.LoadSolutionAsync(fixture.SolutionPath, null, TestSolutionFixture.LoadTimeout);
        return manager;
    }

    // The D20 probe made explicit: the real manager must have loaded the hand-written third project next to the other two.
    private static async Task<PersistentWorkspaceManager> LoadWithExtrasAsync(TestSolutionFixture fixture)
    {
        var manager = await LoadAsync(fixture);
        var solution = await manager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        Assert.That(solution.Projects.Select(project => project.Name), Is.SupersetOf(new[] { CoreFolder, TestsFolder, ExtrasFolder }), "The third project is part of the loaded solution.");
        return manager;
    }

    private static WholeFileWriteService BuildTools(IWorkspaceManager manager, WorkspaceServiceSet workspaceTools)
    {
        var diffEngine = Support.Basic.TestEngines.DiffEngine();
        var validationEngine = Support.Basic.TestEngines.ValidationEngine(manager, diffEngine, NullLogger<ValidationEngine>.Instance);
        return Microsoft.Extensions.DependencyInjection.ActivatorUtilities.CreateInstance<RoslynSentinel.Services.Basic.FileEdits.WholeFileWriteService>(RoslynSentinel.Tests.Support.Basic.TestTools.ToolContainer(manager), manager, validationEngine, diffEngine, NullLogger<WholeFileWriteService>.Instance, Support.Basic.TestEngines.SymbolNavigationEngine(manager, NullLogger<SymbolNavigationEngine>.Instance));
    }

    private static WholeFileWriteService BuildTools(IWorkspaceManager manager) => BuildTools(manager,RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager));

    private static Task<SentinelCallToolResult<NamespaceChangeView>> MoveAsync(WholeFileWriteService tools, string source, string destination, bool addProjectReferences)
    {
        var moves = new List<FileMovePair> { new() { SourcePath = source, DestinationPath = destination } };
        return TestCall.Run(() => tools.MoveFileTool(reason: "test message", moves: moves, namespaceHandling: MoveFileNamespaceHandling.keep, dryRun: false, addProjectReferences: addProjectReferences, addInternalsVisibleTo: false));
    }

    private static string PathIn(TestSolutionFixture fixture, params string[] segments) =>
        Path.Combine(new[] { fixture.SolutionDirectory }.Concat(segments).ToArray());

    // Adds ContosoOrders.Extras to the fixture copy: the csproj, its source files, and the .sln entries (project line plus the four configuration lines).
    // Must run before the solution loads.
    private static void AddExtrasProject(TestSolutionFixture fixture, params (string FileName, string Text)[] files)
    {
        var directory = PathIn(fixture, ExtrasFolder);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, ExtrasFolder + ".csproj"), ExtrasCsproj);
        foreach (var (fileName, text) in files)
        {
            var path = Path.Combine(directory, fileName);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        var solutionText = File.ReadAllText(fixture.SolutionPath);
        var projectBlock = $"Project(\"{{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}}\") = \"{ExtrasFolder}\", \"{ExtrasFolder}\\{ExtrasFolder}.csproj\", \"{ExtrasProjectGuid}\"\r\nEndProject\r\n";
        var projectMarker = solutionText.IndexOf("Project(\"{2150E333", StringComparison.Ordinal);
        Assert.That(projectMarker, Is.GreaterThanOrEqualTo(0), "The fixture .sln keeps its Solution Items project, the anchor for the new project line.");
        solutionText = solutionText.Insert(projectMarker, projectBlock);

        var configurations = string.Concat(
            $"\t\t{ExtrasProjectGuid}.Debug|Any CPU.ActiveCfg = Debug|Any CPU\r\n",
            $"\t\t{ExtrasProjectGuid}.Debug|Any CPU.Build.0 = Debug|Any CPU\r\n",
            $"\t\t{ExtrasProjectGuid}.Release|Any CPU.ActiveCfg = Release|Any CPU\r\n",
            $"\t\t{ExtrasProjectGuid}.Release|Any CPU.Build.0 = Release|Any CPU\r\n");
        var configurationMarker = solutionText.IndexOf("\tEndGlobalSection\r\n\tGlobalSection(SolutionProperties)", StringComparison.Ordinal);
        Assert.That(configurationMarker, Is.GreaterThanOrEqualTo(0), "The fixture .sln keeps its SolutionProperties section, the anchor for the configuration lines.");
        solutionText = solutionText.Insert(configurationMarker, configurations);
        File.WriteAllText(fixture.SolutionPath, solutionText);
    }

    private static string WriteInTests(TestSolutionFixture fixture, string fileName, string text)
    {
        var path = PathIn(fixture, TestsFolder, fileName);
        File.WriteAllText(path, text);
        return path;
    }

    // A Tests file whose only outside dependency is the Core type OrderLine: moved to Extras it needs a ProjectReference Extras -> Core and nothing else.
    private const string UsesCoreText = "namespace ContosoOrders.Tests;\r\n\r\npublic class EdgeHelper\r\n{\r\n    public ContosoOrders.Core.OrderLine? Line { get; set; }\r\n}\r\n";

    private static string ProbeText(int value) => $"namespace ContosoOrders.Core;\r\n\r\npublic class EdgeGateProbe\r\n{{\r\n    public int X() => {value};\r\n}}\r\n";

    // The shared scenario of rows T27.8, T27.9 and T27.12: EdgeHelper.cs (Tests, uses a Core type) moves into the Extras project, which has no reference to Core.
    // The probe file in Core is what the T27.12 foreign writes change.
    private sealed record EdgeScenario(string Source, string Destination, string ExtrasCsprojPath, string ProbePath);

    private static EdgeScenario BuildEdgeScenario(TestSolutionFixture fixture)
    {
        AddExtrasProject(fixture);
        var source = WriteInTests(fixture, "EdgeHelper.cs", UsesCoreText);
        var probe = PathIn(fixture, CoreFolder, "EdgeGateProbe.cs");
        File.WriteAllText(probe, ProbeText(1));
        return new EdgeScenario(source, PathIn(fixture, ExtrasFolder, "Moved", "EdgeHelper.cs"), PathIn(fixture, ExtrasFolder, ExtrasFolder + ".csproj"), probe);
    }

    // A structural (project file) write starts a background reload; it must end before the manager is disposed and before a reloaded solution is read.
    private static async Task WaitForReloadAsync(PersistentWorkspaceManager manager)
    {
        var status = await manager.WaitForLoadAsync(TimeSpan.FromSeconds(120), CancellationToken.None);
        Assert.That(status, Is.EqualTo(SolutionLoadStatus.Loaded), "The background reload after the project file write ended and loaded.");
    }

    // Runs the work on a thread-pool task whose ExecutionContext has flow suppressed, so its flow carries no lease token and no ToolCallContext:
    // it is a foreign writer that waits for the lease like any other (same technique as EdgeGateLeaseTests.StartFromOtherFlow).
    private static Task<ApplyChangesResult> ForeignWriteAsync(PersistentWorkspaceManager manager, string file, int value)
    {
        using (ExecutionContext.SuppressFlow())
        {
            return Task.Run(() => manager.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [file] = ProbeText(value) }, retryCount: 0, validateChanges: false));
        }
    }

    // Every text the caller can read from a result: the error message and the findings on either the error or the success payload.
    private static string AllText(SentinelCallToolResult<NamespaceChangeView> result)
    {
        var parts = new List<string>();
        if (result.ErrorData is { } error)
        {
            parts.Add(error.Message);
            parts.AddRange((error.OtherData ?? []).Select(finding => finding.Message));
        }

        parts.AddRange((result.SuccessData?.OtherData ?? []).Select(finding => finding.Message));
        return string.Join("\n", parts);
    }

    // The compile gate's refusal message names only the files its errors bind to; the diagnostics (with their CS ids) ride on StructuredDetail.
    private static string DetailText(SentinelCallToolResult<NamespaceChangeView> result) =>
        string.Join("\n", (result.ErrorData?.StructuredDetail ?? []).Select(item => System.Text.Json.JsonSerializer.Serialize(item, item.GetType())));

    private static IEnumerable<string> FindingTexts(SentinelCallToolResult<NamespaceChangeView> result) =>
        (result.SuccessData?.OtherData ?? []).Concat(result.ErrorData?.OtherData ?? []).Select(finding => finding.Message);

    // The same three-project shape on the fake, for rows that refuse before any write: Tests -> Core, Extras with no reference. MoveFile reads the sources and the
    // project files from disk (planner, edge writer), so both are written under the temp root; the solution itself is in memory. Applies never reach the disk, so
    // "nothing written" is asserted on the manager (WorkspaceVersion, documents).
    private sealed class InMemoryEdgeSolution : IDisposable
    {
        private readonly InMemoryWorkspace _workspace;

        public InMemoryEdgeSolution(
            (string FileName, string Text)[] coreFiles,
            (string FileName, string Text)[] testFiles,
            (string FileName, string Text)[] extrasFiles)
        {
            var allCoreFiles = coreFiles.Append((FileName: "OrderLine.cs", Text: "namespace ContosoOrders.Core;\r\n\r\npublic class OrderLine\r\n{\r\n}\r\n")).ToArray();
            _workspace = InMemoryWorkspace.CreateTwoProject(CoreFolder, allCoreFiles, TestsFolder, testFiles);

            var solution = _workspace.Manager.CurrentSolution!;
            var core = solution.Projects.Single(project => project.Name == CoreFolder);
            var extrasId = ProjectId.CreateNewId(ExtrasFolder);
            solution = solution.AddProject(Microsoft.CodeAnalysis.ProjectInfo.Create(
                extrasId,
                VersionStamp.Default,
                ExtrasFolder,
                ExtrasFolder,
                LanguageNames.CSharp,
                filePath: PathOf(ExtrasFolder, ExtrasFolder + ".csproj"),
                compilationOptions: core.CompilationOptions,
                parseOptions: core.ParseOptions,
                metadataReferences: core.MetadataReferences));
            foreach (var (fileName, text) in extrasFiles)
            {
                solution = solution.AddDocument(DocumentId.CreateNewId(extrasId), fileName, Microsoft.CodeAnalysis.Text.SourceText.From(text), filePath: PathOf(ExtrasFolder, fileName));
            }

            _workspace.Manager.SetTestSolution(solution);
            _workspace.Manager.SolutionPath = PathOf("ContosoOrders.sln");

            foreach (var project in new[] { CoreFolder, TestsFolder, ExtrasFolder })
            {
                Directory.CreateDirectory(PathOf(project));
                File.WriteAllText(PathOf(project, project + ".csproj"), ExtrasCsproj);
            }

            foreach (var (project, files) in new[] { (CoreFolder, allCoreFiles), (TestsFolder, testFiles), (ExtrasFolder, extrasFiles) })
            {
                foreach (var (fileName, text) in files)
                {
                    File.WriteAllText(PathOf(project, fileName), text);
                }
            }
        }

        public FakeWorkspaceManager Manager => _workspace.Manager;

        public string PathOf(params string[] segments) => _workspace.PathOf(Path.Combine(segments));

        public bool HasDocument(string path) => !Manager.CurrentSolution!.GetDocumentIdsWithFilePath(path).IsEmpty;

        public void Dispose()
        {
            var root = Path.GetDirectoryName(_workspace.PathOf("ContosoOrders.sln"))!;
            _workspace.Dispose();
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    // Heavy fixture: the csproj write, the shared ChangeId and UndoChange are chokepoint behaviour, so the real manager and a loaded third project are needed.
    [Test]
    public async Task AddProjectReferences_On_WritesCsprojUnderSameChangeId_UndoRevertsItAsync()
    {
        using var fixture = new TestSolutionFixture();
        var scenario = BuildEdgeScenario(fixture);
        using var manager = await LoadWithExtrasAsync(fixture);
        var workspaceTools =RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet.Create(manager);
        var tools = BuildTools(manager, workspaceTools);
        var csprojBefore = File.ReadAllBytes(scenario.ExtrasCsprojPath);
        var sourceBefore = File.ReadAllBytes(scenario.Source);
        Assert.That(File.ReadAllText(scenario.ExtrasCsprojPath), Does.Not.Contain("ProjectReference"), "Precondition: Extras references nothing.");

        var result = await MoveAsync(tools, scenario.Source, scenario.Destination, addProjectReferences: true);

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var changeId = result.SuccessData!.ChangeId;
        Assert.That(changeId, Is.Not.Null.And.Not.Empty, "One change covers the move and the project file.");
        var csprojAfter = File.ReadAllText(scenario.ExtrasCsprojPath);
        Assert.That(csprojAfter, Does.Contain("<ProjectReference Include=\"..\\ContosoOrders.Core\\ContosoOrders.Core.csproj\""), "The csproj gained the item with the relative path to Core.");
        Assert.That(File.Exists(scenario.Source), Is.False, "The source is gone.");
        Assert.That(File.ReadAllBytes(scenario.Destination), Is.EqualTo(sourceBefore), "The destination holds the original bytes.");
        Assert.That(result.SuccessData.AffectedFiles.Select(file => Path.GetFullPath(file.Absolute)), Has.Some.EqualTo(Path.GetFullPath(scenario.ExtrasCsprojPath)).IgnoreCase, "The csproj is listed as affected by the same change.");
        // TODO: SIGNAL-GAP: WholeFileWriteService.LiftMoveFacts drops MoveFact.Kind, so the added-edge fact is only identifiable by its message; a per-fact Source or code would replace this text check.
        Assert.That(FindingTexts(result), Has.Some.Contain(ProjectReferenceAddedFragment), "A CsprojEdgeAdded fact names the added edge.");

        await WaitForReloadAsync(manager);
        var reloaded = await manager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var extras = reloaded.Projects.Single(project => project.Name == ExtrasFolder);
        var core = reloaded.Projects.Single(project => project.Name == CoreFolder);
        Assert.That(extras.ProjectReferences.Select(reference => reference.ProjectId), Does.Contain(core.Id), "The reloaded workspace sees the new reference.");

        var undone = await TestCall.Run(() => workspaceTools.WorkspaceFileEdit.UndoChange(reason: "test message", changeId: changeId!));

        Assert.That(undone.IsError, Is.False, undone.ErrorData?.Message);
        Assert.That(File.ReadAllBytes(scenario.ExtrasCsprojPath), Is.EqualTo(csprojBefore), "Undo restores the csproj's original bytes.");
        Assert.That(File.ReadAllBytes(scenario.Source), Is.EqualTo(sourceBefore), "Undo restores the moved file.");
        Assert.That(File.Exists(scenario.Destination), Is.False, "Undo removes the destination.");
        await WaitForReloadAsync(manager);
    }

    // Heavy fixture: same real-manager scenario as T27.8 with the toggle off. The edge is absent, so the compile gate refuses the move (the moved file's Core type no longer
    // resolves in Extras) and the fact is carried by the refusal; csproj and files stay as they were. The fact is asserted in whichever of the two outcomes surfaces it.
    [Test]
    public async Task AddProjectReferences_Off_ReportsFactNamingParameterAsync()
    {
        using var workspace = new InMemoryEdgeSolution([], [("EdgeHelper.cs", UsesCoreText)], []);
        var tools = BuildTools(workspace.Manager);
        var source = workspace.PathOf(TestsFolder, "EdgeHelper.cs");
        var destination = workspace.PathOf(ExtrasFolder, "Moved", "EdgeHelper.cs");
        var extrasCsproj = workspace.PathOf(ExtrasFolder, ExtrasFolder + ".csproj");

        var result = await MoveAsync(tools, source, destination, addProjectReferences: false);

        var surfaced = AllText(result);
        Assert.That(surfaced, Does.Contain(MoveFileParameterNames.AddProjectReferences), "The needed edge is reported as a fact that names the parameter (MissingProjectReference).");
        Assert.That(surfaced, Does.Contain("needs a ProjectReference to 'ContosoOrders.Core'"), "The fact names the edge.");
        Assert.That(result.IsError, Is.True, "Without the edge the moved file does not compile.");
        Assert.That(workspace.Manager.WorkspaceVersion, Is.Zero, "A refused move applies nothing.");
        Assert.That(workspace.HasDocument(source), Is.True, "A refused move leaves the source.");
        Assert.That(workspace.HasDocument(destination), Is.False, "A refused move writes no destination.");
        Assert.That(workspace.HasDocument(extrasCsproj), Is.False, "A toggle that is off never edits the project file.");

        var control = await MoveAsync(tools, source, destination, addProjectReferences: true);

        Assert.That(control.IsError, Is.False, control.ErrorData?.Message);
        Assert.That(workspace.Manager.WorkspaceVersion, Is.EqualTo(1), "Control: with the edge the same move applies.");
        Assert.That(workspace.HasDocument(source), Is.False, "Control: the source is gone.");
        Assert.That(workspace.HasDocument(destination), Is.True, "Control: the destination exists.");
        Assert.That(workspace.HasDocument(extrasCsproj), Is.True, "Control: the project file is part of the applied change.");
    }

    // Heavy fixture: a refusal for a reason that is NOT the edge. EdgeClash.cs needs the edge Extras -> Core (so the gate runs with the toggle on) AND declares a type the Extras
    // project already declares (CS0101 in the destination), so the compile with the edge still fails. CS0246 would mean the edge was not part of the compile.
    [Test]
    public async Task GateRefusal_CsprojNotWrittenAsync()
    {
        using var workspace = new InMemoryEdgeSolution(
            [],
            [("EdgeClash.cs", "namespace ContosoOrders.Shared;\r\n\r\npublic class Clash\r\n{\r\n    public ContosoOrders.Core.OrderLine? Line { get; set; }\r\n}\r\n")],
            [("Clash.cs", "namespace ContosoOrders.Shared;\r\n\r\npublic class Clash\r\n{\r\n}\r\n")]);
        var tools = BuildTools(workspace.Manager);
        var source = workspace.PathOf(TestsFolder, "EdgeClash.cs");
        var destination = workspace.PathOf(ExtrasFolder, "Moved", "EdgeClash.cs");
        var extrasCsproj = workspace.PathOf(ExtrasFolder, ExtrasFolder + ".csproj");

        var result = await MoveAsync(tools, source, destination, addProjectReferences: true);

        Assert.That(result.IsError, Is.True, "The duplicate type breaks the build.");
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
        Assert.That(DetailText(result), Does.Contain("CS0101"), "The refusal names the duplicate definition.");
        Assert.That(DetailText(result), Does.Not.Contain("CS0246"), "OrderLine resolved, so the compile ran with the edge added.");
        Assert.That(workspace.Manager.WorkspaceVersion, Is.Zero, "Nothing is applied when the gate fails.");
        Assert.That(workspace.HasDocument(extrasCsproj), Is.False, "The csproj is written only when the gate passes.");
        Assert.That(workspace.HasDocument(source), Is.True, "The source is untouched.");
        Assert.That(workspace.HasDocument(destination), Is.False, "Nothing reached the destination.");
    }

    // Heavy fixture: Dup is declared in Core and in Extras. EdgeMover moves into Extras and EdgeUser (stays in Tests) uses it, so the gate adds Tests -> Extras; Tests then
    // sees Dup twice (CS0433), an error the new reference itself causes. The gate must refuse it and write nothing.
    [Test]
    public async Task EdgeInducedError_IsRefusedAndNothingWrittenAsync()
    {
        const string dupText = "namespace ContosoOrders.Shared;\r\n\r\npublic class Dup\r\n{\r\n}\r\n";
        const string moverText = "namespace ContosoOrders.Tests;\r\n\r\npublic class EdgeMover\r\n{\r\n}\r\n";
        const string userText = "using ContosoOrders.Shared;\r\n\r\nnamespace ContosoOrders.Tests;\r\n\r\npublic class EdgeUser\r\n{\r\n    public EdgeMover? Mover { get; set; }\r\n\r\n    public Dup? Duplicate { get; set; }\r\n}\r\n";
        using var workspace = new InMemoryEdgeSolution(
            [("Dup.cs", dupText)],
            [("EdgeMover.cs", moverText), ("EdgeUser.cs", userText)],
            [("Dup.cs", dupText)]);
        var tools = BuildTools(workspace.Manager);
        var source = workspace.PathOf(TestsFolder, "EdgeMover.cs");
        var user = workspace.PathOf(TestsFolder, "EdgeUser.cs");
        var destination = workspace.PathOf(ExtrasFolder, "Moved", "EdgeMover.cs");

        var result = await MoveAsync(tools, source, destination, addProjectReferences: true);

        Assert.That(result.IsError, Is.True, "The new reference makes Dup ambiguous in Tests.");
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
        Assert.That(DetailText(result), Does.Contain("CS0433"), "The refusal names the ambiguity the edge causes.");
        Assert.That(workspace.Manager.WorkspaceVersion, Is.Zero, "Nothing is applied when the gate fails.");
        Assert.That(workspace.HasDocument(workspace.PathOf(TestsFolder, TestsFolder + ".csproj")), Is.False, "The Tests project file is unchanged.");
        Assert.That(workspace.HasDocument(workspace.PathOf(ExtrasFolder, ExtrasFolder + ".csproj")), Is.False, "The Extras project file is unchanged.");
        Assert.That(await workspace.Manager.GetDocumentTextAsync(source, ReadSource.Committed, CancellationToken.None), Is.EqualTo(moverText), "The source is untouched.");
        Assert.That(await workspace.Manager.GetDocumentTextAsync(user, ReadSource.Committed, CancellationToken.None), Is.EqualTo(userText), "The remaining file is untouched.");
        Assert.That(workspace.HasDocument(destination), Is.False, "Nothing reached the destination.");
    }

    // Heavy fixture: the retry exists to cover a workspace change between the gate's compile and its apply, so the real chokepoint, the lease and the seam are needed.
    // Attempt 1: the seam performs a foreign write (lease MaxWait short, so it proceeds after the bound while the holder waits for it inside the seam), the apply is refused
    // because the committed solution moved, attempt 2 recomputes the augmented solution from the new committed one and applies.
    [Test]
    [CancelAfter(180000)]
    public async Task WorkspaceMovesBetweenCompileAndApply_RetrySucceedsAsync()
    {
        using var fixture = new TestSolutionFixture();
        var scenario = BuildEdgeScenario(fixture);
        using var manager = await LoadWithExtrasAsync(fixture);
        manager.LoadTracking.Lease.MaxWait = TimeSpan.FromMilliseconds(200);
        var tools = BuildTools(manager);
        var csprojBefore = File.ReadAllText(scenario.ExtrasCsprojPath);
        var sourceBefore = File.ReadAllBytes(scenario.Source);
        var seamCalls = 0;
        ApplyChangesResult? foreign = null;
        tools.BetweenEdgeGateAndApply = async _ =>
        {
            seamCalls++;
            if (seamCalls == 1)
            {
                foreign = await ForeignWriteAsync(manager, scenario.ProbePath, 2);
            }
        };

        var result = await MoveAsync(tools, scenario.Source, scenario.Destination, addProjectReferences: true);

        Assert.That(seamCalls, Is.EqualTo(2), "The first apply was a window miss, so the gate ran its second (and last) attempt.");
        Assert.That(foreign, Is.Not.Null);
        Assert.That(foreign!.IsError, Is.False, foreign.Summary);
        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData!.ChangeId, Is.Not.Null.And.Not.Empty, "The retry's apply recorded its own change.");
        Assert.That(File.ReadAllText(scenario.ExtrasCsprojPath), Is.Not.EqualTo(csprojBefore).And.Contain("<ProjectReference Include=\"..\\ContosoOrders.Core\\ContosoOrders.Core.csproj\""), "The retry wrote the project file.");
        Assert.That(File.Exists(scenario.Source), Is.False, "The source is gone.");
        Assert.That(File.ReadAllBytes(scenario.Destination), Is.EqualTo(sourceBefore), "The destination holds the original bytes.");
        Assert.That(File.ReadAllText(scenario.ProbePath), Does.Contain("=> 2"), "The foreign write stands.");
        Assert.That(AllText(result), Does.Not.Contain(WorkspaceChangedFragment), "A retry that succeeded reports no window-miss fact.");
        Assert.That(manager.LoadTracking.Lease.IsHeld, Is.False, "The gate released the lease.");
        await WaitForReloadAsync(manager);
    }

    // Both attempts are window misses: the seam performs a foreign write each time, so the gate gives up after its single retry. The refusal is the safe one (nothing of the
    // move or the csproj written) and carries the WorkspaceChangedDuringGate fact in its message and findings.
    [Test]
    [CancelAfter(180000)]
    public async Task WorkspaceMovesBetweenCompileAndApply_SecondMiss_ReturnsRefusalWithWorkspaceChangedFactAsync()
    {
        using var fixture = new TestSolutionFixture();
        var scenario = BuildEdgeScenario(fixture);
        using var manager = await LoadWithExtrasAsync(fixture);
        manager.LoadTracking.Lease.MaxWait = TimeSpan.FromMilliseconds(200);
        var tools = BuildTools(manager);
        var csprojBefore = File.ReadAllBytes(scenario.ExtrasCsprojPath);
        var sourceBefore = File.ReadAllBytes(scenario.Source);
        var seamCalls = 0;
        var foreignResults = new List<ApplyChangesResult>();
        tools.BetweenEdgeGateAndApply = async _ =>
        {
            seamCalls++;
            foreignResults.Add(await ForeignWriteAsync(manager, scenario.ProbePath, 1 + seamCalls));
        };

        var result = await MoveAsync(tools, scenario.Source, scenario.Destination, addProjectReferences: true);

        Assert.That(seamCalls, Is.EqualTo(2), "The gate tries exactly twice.");
        Assert.That(foreignResults.Select(foreign => foreign.IsError), Is.All.False, "Both foreign writes landed.");
        Assert.That(result.IsError, Is.True, "A second miss is refused.");
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed), "The refusal comes from the apply that saw a moved workspace.");
        Assert.That(result.ErrorData.OtherData!.Any(finding => finding.Source == "MoveFile" && finding.Severity == FindingSeverity.Warning), Is.True, "The refusal carries a MoveFile warning for the window miss.");
        // TODO: SIGNAL-GAP: WholeFileWriteService.LiftMoveFacts drops MoveFact.Kind; WorkspaceChangedDuringGate is told apart from other MoveFile warnings only by message text.
        Assert.That(FindingTexts(result), Has.Some.Contain(WorkspaceChangedFragment), "The WorkspaceChangedDuringGate fact is a finding on the refusal.");
        Assert.That(File.ReadAllBytes(scenario.ExtrasCsprojPath), Is.EqualTo(csprojBefore), "The csproj is unchanged.");
        Assert.That(File.ReadAllBytes(scenario.Source), Is.EqualTo(sourceBefore), "The source is unchanged.");
        Assert.That(File.Exists(scenario.Destination), Is.False, "Nothing reached the destination.");
        Assert.That(manager.LoadTracking.Lease.IsHeld, Is.False, "The gate released the lease.");
    }
}
