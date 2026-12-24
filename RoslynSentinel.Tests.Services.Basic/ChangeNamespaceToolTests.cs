using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Basic;
using System.Text.Json;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.Refactoring;

namespace RoslynSentinel.Tests.Services.Basic;

// ChangeNamespaceTool wiring (plan Step 33, T33.3 and T33.4): the dryRun flag, UndoChange, and the newNamespace/matchFolder
// either-or check. The apply/undo test runs on a real PersistentWorkspaceManager over a TestSolutionFixture copy, because undo
// restores files on disk. The dry-run and either-or tests run in memory.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("ChangeNamespace")]
public sealed class ChangeNamespaceToolTests
{
    private const string NewNamespace = "ContosoOrders.Core.Modern";
    private const string WidgetRelative = "ContosoOrders.Core/NamespaceToolWidget.cs";
    private const string ConsumerRelative = "ContosoOrders.Core/Consumers/NamespaceToolConsumer.cs";
    private const string WidgetText = "namespace ContosoOrders.Core.Legacy;\r\n\r\npublic class NamespaceToolWidget\r\n{\r\n    public int Size;\r\n}\r\n";
    private const string ConsumerText = "using ContosoOrders.Core.Legacy;\r\n\r\nnamespace ContosoOrders.Core.Consumers;\r\n\r\npublic class NamespaceToolConsumer\r\n{\r\n    public NamespaceToolWidget Item = new NamespaceToolWidget();\r\n}\r\n";

    private static string PathIn(TestSolutionFixture fixture, string relative) => Path.Combine(fixture.SolutionDirectory, relative);

    // Loads the solution, writes the widget and its consumer to disk, then reloads once and acknowledges the external changes.
    private static async Task<PersistentWorkspaceManager> LoadWithFilesAsync(TestSolutionFixture fixture)
    {
        var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        await fixture.AddFileToSolution(manager, WidgetRelative, WidgetText, reloadSolution: false);
        await fixture.AddFileToSolution(manager, ConsumerRelative, ConsumerText, reloadSolution: false);
        await manager.LoadSolutionAsync(fixture.SolutionPath, null, TestSolutionFixture.LoadTimeout);
        manager.Drift.ClearExternalFileChanges();
        return manager;
    }

    [Test]
    public async Task DryRun_ReturnsFileCountsAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((WidgetRelative, WidgetText), (ConsumerRelative, ConsumerText));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var widgetPath = workspace.PathOf(WidgetRelative);

        var result = await TestCall.Run(() => tools.ChangeNamespaceTool(reason: "test message", filePath: widgetPath, newNamespace: NewNamespace, dryRun: true));

        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData?.Status, Is.EqualTo("dry_run_ok"));
        Assert.That(result.SuccessData?.Note, Does.Not.Contain("returnDiff"), "ChangeNamespace declares no returnDiff parameter, so the note must not name it.");
        Assert.That(result.SuccessData?.AffectedFiles, Has.Count.EqualTo(2), "The widget and its consumer both change, so the dry run counts two files.");
        Assert.That(workspace.ReadText(WidgetRelative), Is.EqualTo(WidgetText), "A dry run must not write the widget.");
        Assert.That(workspace.ReadText(ConsumerRelative), Is.EqualTo(ConsumerText), "A dry run must not write the consumer.");
        Assert.That(workspace.Manager.WorkspaceVersion, Is.EqualTo(0), "A dry run applies nothing.");
    }

    [Test]
    public async Task UndoChange_RestoresAll()
    {
        using var fixture = new TestSolutionFixture();
        using var manager = await LoadWithFilesAsync(fixture);
        using var provider = Support.Basic.TestTools.ToolContainer(manager);
        var tools = ActivatorUtilities.CreateInstance<CoreRefactoringService>(provider);
        var workspaceTools =new RoslynSentinel.Tests.Support.Basic.ToolServiceSets.WorkspaceServiceSet(WorkspaceHealthMisc: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.WorkspaceManagement.WorkspaceHealthMiscService>(provider), WorkspaceBuildTest: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.BuildTest.WorkspaceBuildTestService>(provider), WorkspaceFileEdit: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.FileEdits.WorkspaceFileEditService>(provider), WorkspaceManagement: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.WorkspaceManagement.WorkspaceManagementService>(provider), WorkspaceReadNavigation: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Core.Navigation.WorkspaceReadNavigationService>(provider), Search: Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.Navigation.SearchService>(provider));
        var widgetPath = PathIn(fixture, WidgetRelative);
        var consumerPath = PathIn(fixture, ConsumerRelative);
        var widgetBefore = await File.ReadAllTextAsync(widgetPath);
        var consumerBefore = await File.ReadAllTextAsync(consumerPath);

        var applied = await TestCall.Run(() => tools.ChangeNamespaceTool(reason: "test message", filePath: widgetPath, newNamespace: NewNamespace));

        Assert.That(applied.IsError, Is.False);
        Assert.That(applied.SuccessData?.Status, Is.EqualTo("applied"));
        Assert.That(applied.SuccessData?.ChangeId, Is.Not.Null.And.Not.Empty);
        Assert.That(await File.ReadAllTextAsync(widgetPath), Does.Contain($"namespace {NewNamespace};"));

        var undo = await TestCall.Run(() => workspaceTools.WorkspaceFileEdit.UndoChange(reason: "test message", changeId: applied.SuccessData!.ChangeId!));

        Assert.That(undo.IsError, Is.False);
        Assert.That(await File.ReadAllTextAsync(widgetPath), Is.EqualTo(widgetBefore), "Undo restores the widget to its pre-apply text.");
        Assert.That(await File.ReadAllTextAsync(consumerPath), Is.EqualTo(consumerBefore), "Undo restores the consumer to its pre-apply text.");
    }

    [Test]
    public async Task NeitherOrBothOfNewNamespaceAndMatchFolder_InvalidArgument()
    {
        using var workspace = InMemoryWorkspace.Create(("Refactor.cs", "public class Refactor\r\n{\r\n}\r\n"));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var path = workspace.PathOf("Refactor.cs");

        var neither = await TestCall.Run(() => tools.ChangeNamespaceTool(reason: "test message", filePath: path));
        var both = await TestCall.Run(() => tools.ChangeNamespaceTool(reason: "test message", filePath: path, newNamespace: NewNamespace, matchFolder: true));

        Assert.That(neither.IsError, Is.True);
        Assert.That(neither.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(both.IsError, Is.True);
        Assert.That(both.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    private static (string Relative, string Text) MapFile(string name)
        => ($"ContosoOrders.Core/{name}.cs", $"namespace ContosoOrders.Core.Legacy;\r\n\r\npublic class {name}\r\n{{\r\n}}\r\n");

    private static InMemoryWorkspace MappingWorkspace()
        => InMemoryWorkspace.Create(MapFile("MapOne"), MapFile("MapTwo"), MapFile("MapThree"));

    [Test]
    public async Task Mappings_OverThreeFiles_ChangeThreeFilesInOneDryRun()
    {
        using var workspace = MappingWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<CoreRefactoringService>(workspace.Manager);
        var mappings = new Dictionary<string, string>
        {
            [workspace.PathOf(MapFile("MapOne").Relative)] = "ContosoOrders.Core.A",
            [workspace.PathOf(MapFile("MapTwo").Relative)] = "ContosoOrders.Core.B",
            [workspace.PathOf(MapFile("MapThree").Relative)] = "ContosoOrders.Core.C",
        };

        var result = await TestCall.Run(() => tools.ChangeNamespaceTool(reason: "test message", filePath: null, dryRun: true, mappings: mappings));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData?.Status, Is.EqualTo("dry_run_ok"));
        Assert.That(result.SuccessData?.AffectedFiles, Has.Count.EqualTo(3), "One call, one plan: the three mapped files are all in the one change.");
    }

    [Test]
    public async Task Mappings_WithFilePath_InvalidArgument_AndTheMappingsOnlyRetrySucceeds()
    {
        using var workspace = MappingWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<CoreRefactoringService>(workspace.Manager);
        var one = workspace.PathOf(MapFile("MapOne").Relative);
        var mappings = new Dictionary<string, string> { [one] = "ContosoOrders.Core.A" };

        var mixed = await TestCall.Run(() => tools.ChangeNamespaceTool(reason: "test message", filePath: one, newNamespace: NewNamespace, dryRun: true, mappings: mappings));
        // The refusal says to pass only mappings; that is the retry run here.
        var retry = await TestCall.Run(() => tools.ChangeNamespaceTool(reason: "test message", filePath: null, dryRun: true, mappings: mappings));

        Assert.That(mixed.IsError, Is.True);
        Assert.That(mixed.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(retry.IsError, Is.False, retry.ErrorData?.Message);
    }

    [Test]
    public async Task Mappings_EntryWithoutNamespaceOrPath_InvalidArgument_AndTheRetryWithoutItSucceeds()
    {
        using var workspace = MappingWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<CoreRefactoringService>(workspace.Manager);
        var one = workspace.PathOf(MapFile("MapOne").Relative);
        var two = workspace.PathOf(MapFile("MapTwo").Relative);
        var noNamespace = new Dictionary<string, string> { [one] = "ContosoOrders.Core.A", [two] = " " };
        var noPath = new Dictionary<string, string> { [one] = "ContosoOrders.Core.A", [" "] = "ContosoOrders.Core.B" };
        var withoutBad = new Dictionary<string, string> { [one] = "ContosoOrders.Core.A" };

        var first = await TestCall.Run(() => tools.ChangeNamespaceTool(reason: "test message", filePath: null, mappings: noNamespace, dryRun: true));
        var second = await TestCall.Run(() => tools.ChangeNamespaceTool(reason: "test message", filePath: null, mappings: noPath, dryRun: true));
        var retry = await TestCall.Run(() => tools.ChangeNamespaceTool(reason: "test message", filePath: null, mappings: withoutBad, dryRun: true));
        // The folder-path form the caller can use instead of a namespace for an entry's path.
        var folderForm = await TestCall.Run(() => tools.ChangeNamespaceTool(reason: "test message", filePath: two, matchFolder: true, dryRun: true));

        Assert.That(first.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(second.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(retry.IsError, Is.False, retry.ErrorData?.Message);
        Assert.That(folderForm.IsError, Is.False, folderForm.ErrorData?.Message);
    }

    [Test]
    public async Task Mappings_TwoSpellingsOfOnePath_InvalidArgument_AndTheRetryKeepingTheFirstSucceeds()
    {
        using var workspace = MappingWorkspace();
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<CoreRefactoringService>(workspace.Manager);
        var one = workspace.PathOf(MapFile("MapOne").Relative);
        var again = Path.Combine(Path.GetDirectoryName(one)!, ".", Path.GetFileName(one));
        var twice = new Dictionary<string, string> { [one] = "ContosoOrders.Core.A", [again] = "ContosoOrders.Core.B" };
        var firstOnly = new Dictionary<string, string> { [one] = "ContosoOrders.Core.A" };

        var result = await TestCall.Run(() => tools.ChangeNamespaceTool(reason: "test message", filePath: null, mappings: twice, dryRun: true));
        var retry = await TestCall.Run(() => tools.ChangeNamespaceTool(reason: "test message", filePath: null, mappings: firstOnly, dryRun: true));

        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(retry.IsError, Is.False, retry.ErrorData?.Message);
    }

    [Test]
    public async Task DryRun_ReportsStaleStringAndCommentMentionsOnTheWire()
    {
        const string notes = "namespace ContosoOrders.Core.Consumers;\r\n\r\npublic class NamespaceToolNotes\r\n{\r\n    // see Legacy.NamespaceToolWidget.Size\r\n    public string Name = \"ContosoOrders.Core.Legacy.\" + \"NamespaceToolWidget\";\r\n    // NamespaceToolWidget and Other.Legacy.NamespaceToolWidget stay\r\n}\r\n";
        const string notesRelative = "ContosoOrders.Core/Consumers/NamespaceToolNotes.cs";
        using var workspace = InMemoryWorkspace.Create((WidgetRelative, WidgetText), (ConsumerRelative, ConsumerText), (notesRelative, notes));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.ChangeNamespaceTool(reason: "test message", filePath: workspace.PathOf(WidgetRelative), newNamespace: NewNamespace, dryRun: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var view = result.SuccessData!;
        Assert.That(view.ResidualMentions?.Total, Is.EqualTo(2));
        Assert.That(view.ResidualMentions!.ByBucket, Is.EquivalentTo(new Dictionary<string, int> { ["comment"] = 1, ["string"] = 1 }));
        var wire = JsonSerializer.SerializeToNode(result, RoslynSentinel.Common.Envelope.WireJson.Options)!["successData"]!;
        Assert.That(wire["residualMentions"]?["total"]?.GetValue<int>(), Is.EqualTo(2), "The declared result type carries the view's properties to the wire.");
        Assert.That(wire["residualMentionsNote"], Is.Not.Null);
    }

    [Test]
    public async Task DryRun_WithoutStaleMentions_OmitsTheReport()
    {
        using var workspace = InMemoryWorkspace.Create((WidgetRelative, WidgetText), (ConsumerRelative, ConsumerText));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.ChangeNamespaceTool(reason: "test message", filePath: workspace.PathOf(WidgetRelative), newNamespace: NewNamespace, dryRun: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData!.ResidualMentions, Is.Null);
        Assert.That(result.SuccessData!.ResidualMentionsNote, Is.Null);
    }
}
