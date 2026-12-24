using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Core.Data;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

// Project-name not-found facts and options (Step 5d-3). Through-tool cases use MoveAllTypesToFiles scope=project; the
// in-memory workspace names its only project "InMemoryProject", so the candidate case misspells that name.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class ProjectNameMissTests
{
    private const string Source = "public class Alpha\r\n{\r\n}\r\n\r\npublic class Beta\r\n{\r\n}\r\n";

    [Test]
    public async Task MoveAllTypesToFiles_ProjectNameMisspelt_ReturnsDidYouMeanWithRetryOptionAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create(("Types.cs", Source));
        var before = workspace.ReadText("Types.cs");
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveAllTypesToFilesTool(reason: "test message", scope: ScopeLevel.project, target: "InMemoryProjct"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData.Message;
        Assert.That(message, Does.Contain("Did you mean 'InMemoryProject'"));
        Assert.That(message, Does.Contain("Retry with projectName: 'InMemoryProject'"));
        Assert.That(message, Does.Contain("Loaded projects: InMemoryProject."));
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(workspace.ReadText("Types.cs"), Is.EqualTo(before), "A not-found project must not write any file.");
    }

    [Test]
    public async Task MoveAllTypesToFiles_ProjectNameWithNoSimilarName_StatesNoSimilarNameAndListsProjects()
    {
        using var workspace = InMemoryWorkspace.Create(("Types.cs", Source));
        var before = workspace.ReadText("Types.cs");
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.MoveAllTypesToFilesTool(reason: "test message", scope: ScopeLevel.project, target: "Zzz.Missing"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData.Message;
        Assert.That(message, Does.Contain("No loaded project has a similar name to 'Zzz.Missing'"));
        Assert.That(message, Does.Contain("Loaded projects:"));
        Assert.That(message, Does.Not.Contain("Did you mean"));
        Assert.That(message, Does.Not.Contain("tell the user"));
        Assert.That(message, Does.Not.Contain("You MUST"));
        Assert.That(workspace.ReadText("Types.cs"), Is.EqualTo(before), "A not-found project must not write any file.");
    }

    [Test]
    public void ProjectNotFoundDetail_Build_WithCandidate_NamesRetryOptionAndLoadedProject()
    {
        var text = ProjectNotFoundDetail.Build("ContosoOrders.Cor", new[] { "ContosoOrders.Core" });
        Assert.That(text, Does.StartWith("Project 'ContosoOrders.Cor' was not found among the 1 loaded project(s); project names are compared ignoring case."));
        Assert.That(text, Does.Contain("Did you mean 'ContosoOrders.Core'? Retry with projectName: 'ContosoOrders.Core'."));
        Assert.That(text, Does.Not.Contain("No loaded project has a similar name"));
        Assert.That(text, Does.EndWith("Loaded projects: ContosoOrders.Core."));
    }

    [Test]
    public void ProjectNotFoundDetail_Build_WithoutCandidate_StatesNoSimilarNameAndCapsListAtTen()
    {
        var names = Enumerable.Range(1, 12).Select(i => $"Lib{i:00}").ToList();
        var text = ProjectNotFoundDetail.Build("Zzz.Missing", names);
        Assert.That(text, Does.StartWith("Project 'Zzz.Missing' was not found among the 12 loaded project(s); project names are compared ignoring case."));
        Assert.That(text, Does.Contain("No loaded project has a similar name to 'Zzz.Missing'."));
        Assert.That(text, Does.Not.Contain("Did you mean"));
        Assert.That(text, Does.Contain("Lib10"));
        Assert.That(text, Does.Not.Contain("Lib11"));
        Assert.That(text, Does.Contain("(+2 more)."));
    }

    [Test]
    public async Task LocateSymbol_UnknownProject_ThrowsNotFound()
    {
        using var workspace = InMemoryWorkspace.Create(("Types.cs", Source));
        var symbols = Support.Basic.TestTools.Create<SymbolNavigationService>(workspace.Manager);
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await symbols.LocateSymbol(reason: "test message", symbolName: "Alpha", projectName: "Zzz.Missing"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Project));
        Assert.That(ex.MissingTargetName, Is.EqualTo("Zzz.Missing"));
    }

    [Test]
    public async Task LocateSymbol_BlankProject_SearchesEveryProjectAndDoesNotThrow()
    {
        using var workspace = InMemoryWorkspace.Create(("Types.cs", Source));
        var symbols = Support.Basic.TestTools.Create<SymbolNavigationService>(workspace.Manager);
        object? found = null;
        await Assert.DoesNotThrowAsync(async () => found = await symbols.LocateSymbol(reason: "test message", symbolName: "Alpha", projectName: "  "));
        Assert.That(((SymbolSearchResult)found!).Matches, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task ListAll_UnknownProject_ThrowsNotFound()
    {
        using var workspace = InMemoryWorkspace.Create(("Types.cs", Source));
        var navigation = Support.Basic.TestTools.Create<WorkspaceReadNavigationService>(workspace.Manager);
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await navigation.ListAll(reason: "test message", projectName: "Zzz.Missing"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Project));
        Assert.That(ex.MissingTargetName, Is.EqualTo("Zzz.Missing"));
    }

    [Test]
    public async Task ListAll_BlankProject_ListsEveryProjectAndDoesNotThrow()
    {
        using var workspace = InMemoryWorkspace.Create(("Types.cs", Source));
        var navigation = Support.Basic.TestTools.Create<WorkspaceReadNavigationService>(workspace.Manager);
        object? listed = null;
        await Assert.DoesNotThrowAsync(async () => listed = await navigation.ListAll(reason: "test message", projectName: "  "));
        Assert.That(((SymbolListResult)listed!).Symbols.Select(s => s.Name), Does.Contain("Alpha"));
    }
}
