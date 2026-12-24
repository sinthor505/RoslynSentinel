// Battery #35 -> upgrade_to_file_scoped_namespace.

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Engines.Modernization;

[TestFixture]
[Category("SymbolNavigationEngine")] // sentinel:auto-category
public class BatteryThirtyFiveFileScopedNamespaceTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private SyntaxUpgradeEngine _syntaxUpgradeEngine = null!;

    [SetUp]
    public void SetUp()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _syntaxUpgradeEngine = TestEngines.SyntaxUpgradeEngine(_workspaceManager, TestEngines.SentinelConfiguration());
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // ======================================================================
    // upgrade_to_file_scoped_namespace
    // ======================================================================

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UpgradeToFileScopedNamespace_BlockForm_ConvertedSuccessfully()
    {
        const string src = @"namespace MyApp
{
    public class Foo
    {
        public int Value { get; set; }
    }
}";
        SetSource(src, "Foo.cs");
        var result = await _syntaxUpgradeEngine.UpgradeToFileScopedNamespaceAsync("Foo.cs");

        Assert.That(result.UpdatedText, Does.Not.StartWith("// "),
            "Should return converted code, not an error/message comment");
        Assert.That(result.UpdatedText, Does.Contain("namespace MyApp;"),
            "Should use file-scoped namespace syntax (semicolon form)");
        Assert.That(result.UpdatedText, Does.Not.Contain("namespace MyApp\n{").And.Not.Contain("namespace MyApp\r\n{"),
            "Block-form namespace braces should be gone");
        Assert.That(result.UpdatedText, Does.Contain("class Foo"), "Class body should be preserved");
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UpgradeToFileScopedNamespace_AlreadyFileScoped_ReturnsMessage()
    {
        const string src = "namespace MyApp;\npublic class Bar {}";
        SetSource(src, "Bar.cs");
        var result = await _syntaxUpgradeEngine.UpgradeToFileScopedNamespaceAsync("Bar.cs");

        Assert.That(result.Message, Does.StartWith("// Already"),
            "Should return message when namespace is already file-scoped");
        Assert.That(result.Outcome, Is.EqualTo(RoslynSentinel.Engines.Core.EditApplication.EditOutcome.AlreadyInTargetState));
        Assert.That(result.UpdatedText, Is.EqualTo(src), "No change, so the text is returned unchanged");
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UpgradeToFileScopedNamespace_NoNamespace_ThrowsNotFound()
    {
        const string src = "public class Global {}";
        SetSource(src, "Global.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _syntaxUpgradeEngine.UpgradeToFileScopedNamespaceAsync("Global.cs"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UpgradeToFileScopedNamespace_PreservesUsingsAndMembers()
    {
        const string src = @"using System;
using System.Collections.Generic;
namespace MyApp
{
    public interface IFoo { void Do(); }
    public class FooImpl : IFoo { public void Do() {} }
}";
        SetSource(src, "Multi.cs");
        var result = await _syntaxUpgradeEngine.UpgradeToFileScopedNamespaceAsync("Multi.cs");

        Assert.That(result.UpdatedText, Does.Contain("namespace MyApp;"), "File-scoped namespace should be present");
        Assert.That(result.UpdatedText, Does.Contain("IFoo"), "Interface should be preserved");
        Assert.That(result.UpdatedText, Does.Contain("FooImpl"), "Class should be preserved");
    }
}
