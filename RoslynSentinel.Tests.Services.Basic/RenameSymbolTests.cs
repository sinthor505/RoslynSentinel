using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using static RoslynSentinel.Tests.Support.Sources;
using RoslynSentinel.Tools.Basic;
using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Tests.Services.Basic;

// In-memory (FakeWorkspaceManager) tests for RenameSymbolTool; moved out of BatteryTwentyFourTests so they cannot leak files into the bin dir.
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class RenameSymbolTests
{
    private static readonly string SimpleSource = Sources.Order;

    private static readonly string CrlfSimpleSource = Crlf(SimpleSource);

    // RenameSymbolTool takes a SymbolHandle (projectName, docCommentId) instead of (filepath, methodName, contextSnippet),
    // so the handle is located via SymbolNavigationEngine first, matching how an agent calls LocateSymbolTool before RenameSymbolTool.
    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    [Category("SymbolLocation")] // sentinel:auto-category
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task RenameSymbol_ValidSymbol_RewritesDeclaration()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        using var provider = Support.Basic.TestTools.ToolContainer(workspace.Manager);
        var tools = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(provider);
        var symbolNavEngine = provider.GetRequiredService<SymbolNavigationEngine>();
        // "GetLabel" is declared on both Order and IService in SimpleSource -> disambiguate.
        var located = await symbolNavEngine.LocateSymbolAsync("GetLabel", containingType: "Order");
        var handle = located.Single();
        var result = await TestCall.Run(() => tools.RenameSymbol(reason: "test message", projectName: handle.ProjectName, docCommentId: handle.DocCommentId!, newName: "GetDisplayLabel"));
        Assert.That(result, Is.Not.Null);
        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        var orderText = workspace.ReadText("Order.cs");
        Assert.That(orderText, Does.Contain("public string GetDisplayLabel()"));
        Assert.That(orderText, Does.Not.Contain("public string GetLabel()"));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task RenameSymbol_NonExistentSymbol_ReturnsErrorObject()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(workspace.Manager);
        var result = await TestCall.Run(() => tools.RenameSymbol(reason: "test message", projectName: "TestProj", docCommentId: "M:TestProj.Order.NoSuchSymbol", newName: "NewName"));
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData, Is.Not.Null);
        // FakeWorkspaceManager shares the production not-found path (SymbolWireResolver): with no similar declared name in the
        // project, the miss carries the NoSimilarName orientation fact for the container's file and no retry candidate.
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo("NotFound"));
        Assert.That(result.ErrorData!.Facts.OfType<RoslynSentinel.Common.NotFound.DeclarationNotFoundHint>().Select(hint => (hint.Key, System.IO.Path.GetFileName(hint.FilePath))),
            Does.Contain((RoslynSentinel.Common.NotFound.DeclarationNotFoundHintKey.NoSimilarName, "Order.cs")));
        Assert.That(result.ErrorData!.Facts.OfType<RoslynSentinel.Common.NotFound.RetryTargetHint>(), Is.Empty, "no candidate, so no retry");
    }

    // A rename onto an existing signature must be refused by the compile gate, with the duplicate-definition hint, and leave the file untouched.
    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task RenameSymbol_NewNameCollidesWithExistingMemberSignature_IsRefusedAndWritesNothing()
    {
        const string collideSource = "namespace TestProj;\npublic class Widget\n{\n    public int Alpha() => 1;\n    public int Beta() => 2;\n}\n";
        using var workspace = InMemoryWorkspace.Create(("Collide.cs", Crlf(collideSource)));
        using var provider = Support.Basic.TestTools.ToolContainer(workspace.Manager);
        var tools = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(provider);
        var symbolNavEngine = provider.GetRequiredService<SymbolNavigationEngine>();
        var located = await symbolNavEngine.LocateSymbolAsync("Alpha", containingType: "Widget");
        var handle = located.Single();
        var result = await TestCall.Run(() => tools.RenameSymbol(reason: "test message", projectName: handle.ProjectName, docCommentId: handle.DocCommentId!, newName: "Beta"));
        var errorText = $"{result.ErrorData?.Message}\n{result.ErrorData?.Detail}";
        var diag = $"errorText=[{errorText}]";
        Assert.That(result.IsError, Is.True, diag);
        Assert.That(errorText, Does.Contain("collides with an existing declaration"), diag);
        Assert.That(errorText, Does.Contain("CS0111"), diag);
        var collideText = workspace.ReadText("Collide.cs");
        Assert.That(collideText, Does.Contain("public int Alpha()"), "The refused rename must leave Alpha in place.");
        Assert.That(collideText.Split("Beta(").Length - 1, Is.EqualTo(1), "The refused rename must not write a second Beta.");
    }

    [Test]
    [Category("RefactoringSignatureTools")]
    public async Task RenameSymbol_ToItsCurrentName_SucceedsAndChangesNothing()
    {
        using var workspace = InMemoryWorkspace.Create(("Order.cs", CrlfSimpleSource));
        using var provider = Support.Basic.TestTools.ToolContainer(workspace.Manager);
        var tools = Microsoft.Extensions.DependencyInjection.ActivatorUtilities.GetServiceOrCreateInstance<RoslynSentinel.Services.Basic.Refactoring.RefactoringSignatureService>(provider);
        var symbolNavEngine = provider.GetRequiredService<SymbolNavigationEngine>();
        var located = await symbolNavEngine.LocateSymbolAsync("GetLabel", containingType: "Order");
        var handle = located.Single();

        var result = await TestCall.Run(() => tools.RenameSymbol(reason: "test message", projectName: handle.ProjectName, docCommentId: handle.DocCommentId!, newName: "GetLabel"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var view = (RenameSymbolView)result.SuccessData!;
        Assert.That(view.FilesChanged, Is.Zero);
        Assert.That(view.ChangeId, Is.Null);
        Assert.That(view.OtherData?.Select(o => o.Source), Is.EqualTo(new[] { "RenameSymbol" }));
        Assert.That(workspace.ReadText("Order.cs"), Is.EqualTo(CrlfSimpleSource));
    }
}
