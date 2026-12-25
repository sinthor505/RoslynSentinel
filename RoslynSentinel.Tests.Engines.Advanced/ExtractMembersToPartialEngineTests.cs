using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Tests.Fakes;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
[Category("AdvancedRefactoringTools")] // sentinel:auto-category
public class ExtractMembersToPartialEngineTests
{
    private IWorkspaceManager _workspaceManager;
    private StructuralRefactoringEngine _structuralRefactoringEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _structuralRefactoringEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", new[] { (fileName, source) });
        _workspaceManager.SetTestSolution(solution);
    }

    // ── Bug 62: ExtractMembersToPartial -> Missing Namespace + Usings ─────────
    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task BUG_62_ExtractMembersToPartial_IncludesNamespaceAndUsings()
    {
        const string code = @"using System;
using System.Collections.Generic;

namespace MyApp.Services
{
    public partial class DataService
    {
        public void Method1() { }
        public void Method2() { }
    }
}";
        SetSource(code, "DataService.cs");
        var result = await _structuralRefactoringEngine.ExtractMembersToPartialAsync("DataService.cs", "DataService", new[] { "Method1" });
        Assert.That(result, Is.Not.Null, "Should return a result");
        Assert.That(result, Is.Not.Empty, "Should contain extracted file");
        // Get the extracted partial file content
        var partialFileContent = result.Values.First();
        // The result should contain namespace declaration
        Assert.That(partialFileContent, Does.Contain("namespace MyApp.Services"), "Extracted partial file must include the namespace");
        // Should also include usings
        Assert.That(partialFileContent, Does.Contain("using System;"), "Extracted partial file must include usings");
        // Should contain the extracted method
        Assert.That(partialFileContent, Does.Contain("Method1"), "Extracted partial file must contain the extracted method");
    }
}
