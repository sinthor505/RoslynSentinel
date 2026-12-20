#pragma warning disable CS8618
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;

using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace RoslynSentinel.Tests.Engines.Modernization;

[TestFixture]
[Category("BackgroundServiceModernizationEngine")] // sentinel:auto-category
public class BackgroundServiceModernizationEngineTests
{
    private IWorkspaceManager _workspaceManager;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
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

    [Test]
    public async Task ConvertToBackgroundService_ValidClass_AddsBackgroundServiceBase()
    {
        SetSource(@"
public class DataSyncWorker
{
    public void DoWork() { }
}");
        var result = await Support.Basic.TestTools.Create<BackgroundServiceModernizationEngine>(_workspaceManager).ModernizeToBackgroundServiceAsync("Test.cs", "DataSyncWorker");
        Assert.That(result.UpdatedText, Does.Contain("BackgroundService"), "Should inherit from BackgroundService");
        Assert.That(result.UpdatedText, Does.Contain("Microsoft.Extensions.Hosting"), "Should add Hosting using directive");
    }

    [Test]
    public async Task ConvertToBackgroundService_ValidClass_AddsExecuteAsyncOverride()
    {
        SetSource(@"
public class CacheWarmupWorker { public void Initialize() { } }");
        var result = await Support.Basic.TestTools.Create<BackgroundServiceModernizationEngine>(_workspaceManager).ModernizeToBackgroundServiceAsync("Test.cs", "CacheWarmupWorker");
        Assert.That(result.UpdatedText, Does.Contain("ExecuteAsync"), "Should inject ExecuteAsync override");
        Assert.That(result.UpdatedText, Does.Contain("CancellationToken"), "ExecuteAsync must accept CancellationToken");
        Assert.That(result.UpdatedText, Does.Contain("stoppingToken"), "Conventional parameter name for BackgroundService");
    }

    [Test]
    public async Task ConvertToBackgroundService_ExistingInterface_IsKeptAfterBackgroundService()
    {
        SetSource(@"
using System;

public class W : IDisposable
{
    public void Dispose() { }
}");
        var result = await Support.Basic.TestTools.Create<BackgroundServiceModernizationEngine>(_workspaceManager).ModernizeToBackgroundServiceAsync("Test.cs", "W");
        Assert.That(result.UpdatedText, Does.Match(@"class W\s*:\s*BackgroundService\s*,\s*IDisposable"), "BackgroundService first, existing interface kept");
        var syntaxErrors = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(result.UpdatedText)
            .GetDiagnostics()
            .Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error)
            .Select(d => d.ToString())
            .ToList();
        Assert.That(syntaxErrors, Is.Empty);
    }

    [Test]
    public async Task ConvertToBackgroundService_NonInterfaceBaseClass_IsRefusedNamingTheBase()
    {
        const string source = @"
using System;

public class Foo { }

public class W : Foo, IDisposable
{
    public void Dispose() { }
}";
        SetSource(source);
        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () => await Support.Basic.TestTools.Create<BackgroundServiceModernizationEngine>(_workspaceManager).ModernizeToBackgroundServiceAsync("Test.cs", "W"));
        Assert.That(ex!.Message, Does.Contain("Class 'W' already derives from 'Foo'"));
        Assert.That(ex.Message, Does.Contain("Convert it manually or remove the base class first"));
        // The refusal happens before any text is produced, so the committed document is unchanged.
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var text = await solution.Projects.SelectMany(p => p.Documents).Single(d => d.Name == "Test.cs").GetTextAsync();
        Assert.That(text.ToString(), Is.EqualTo(source));
    }

    [Test]
    public async Task ConvertToBackgroundService_UnresolvedBaseType_IsRefusedNamingTheBase()
    {
        SetSource(@"
public class W : Missing
{
}");
        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () => await Support.Basic.TestTools.Create<BackgroundServiceModernizationEngine>(_workspaceManager).ModernizeToBackgroundServiceAsync("Test.cs", "W"));
        Assert.That(ex!.Message, Does.Contain("Class 'W'"));
        Assert.That(ex.Message, Does.Contain("'Missing'"));
    }

    [Test]
    public async Task ConvertToBackgroundService_ClassNotFound_ThrowsException()
    {
        SetSource("public class Foo { }", "Test.cs");
        await Assert.ThrowsAsync<NotFoundException>(async () => await Support.Basic.TestTools.Create<BackgroundServiceModernizationEngine>(_workspaceManager).ModernizeToBackgroundServiceAsync("Test.cs", "NonExistentClass"));
    }
}// ════════════════════════════════════════════════════════════════════════════════
