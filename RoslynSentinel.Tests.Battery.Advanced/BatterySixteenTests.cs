using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Basic;

using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Advanced;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Battery.Advanced;
// ────────────────────────────────────────────────────────────────────────────
// Battery #16 -> DependencyInjectionEngine,
//               GranularRefactoringEngine, HealthOrchestrationEngine
// ────────────────────────────────────────────────────────────────────────────
[TestFixture]
[Category("DependencyInjectionEngine")] // sentinel:auto-category
public class DependencyInjectionEngineTests
{
    private FakeWorkspaceManager _mgr = null!;
    private DependencyInjectionEngine _engine = null!;
    [SetUp]
    public void SetUp()
    {
        _mgr = FakeWorkspaceManager.ReadWrite();
        _engine = TestEnginesAdvanced.DependencyInjectionEngine(_mgr);
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Other.cs", "public class Other {}")]));
    }

    [TearDown]
    public void TearDown()
    {
        _mgr?.Dispose();
    }
    [Test]
    public async Task AnalyzeDependencies_UnknownFile_ThrowsFileNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.AnalyzeDependenciesAsync("NoSuchFile.cs", "MyClass"));
    }

    [Test]
    public async Task AnalyzeDependencies_ClassMissingFromExistingFile_ThrowsWithCandidate()
    {
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Foo.cs", "public class Foo { }")]));
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.AnalyzeDependenciesAsync("Foo.cs", "Bar"));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Class), "missing class should report the Class kind");
        Assert.That(ex.MissingTargetName, Is.EqualTo("Bar"), "missing class should report the requested name");
        Assert.That(ex.Message, Does.Contain("Foo"), "message should list the class that does exist in the file");
    }

    [Test]
    public async Task AddDependency_ClassMissingFromExistingFile_ThrowsWithCandidate()
    {
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Foo.cs", "public class Foo { }")]));
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.AddDependencyAsync("Foo.cs", "Bar", "IService", "Service"));
        Assert.That(ex.MissingTargetKind, Is.EqualTo(MissingTargetKinds.Class), "missing class should report the Class kind");
        Assert.That(ex.MissingTargetName, Is.EqualTo("Bar"), "missing class should report the requested name");
        Assert.That(ex.Message, Does.Contain("Foo"), "message should list the class that does exist in the file");
    }

    [Test]
    public async Task FindDiRegistrations_UnknownFile_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.FindDiRegistrationsAsync(filePath: "NoSuchFile.cs"));
    }

    [Test]
    public async Task FindDiRegistrations_UnknownProject_ThrowsNotFound()
    {
        await Assert.ThrowsAsync<NotFoundException>(async () => await _engine.FindDiRegistrationsAsync(projectName: "NoSuchProject"));
    }

    [Test]
    public async Task FindDiRegistrations_WithBuilderCalls_ReturnsRegistrations()
    {
        const string source = @"
using Microsoft.Extensions.DependencyInjection;
public static class ServiceExtensions
{
    public static void Register(IServiceCollection services)
    {
        services.AddSingleton<IMyService, MyServiceImpl>();
        services.AddScoped<IOrderService, OrderService>();
    }
}";
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("ServiceExtensions.cs", source)]));
        var registrations = await _engine.FindDiRegistrationsAsync(filePath: "ServiceExtensions.cs");
        Assert.That(registrations, Has.Count.EqualTo(2), "AddSingleton and AddScoped should yield two registrations");
        Assert.That(registrations[0].ServiceType.ToString(), Does.Contain("IMyService"), "first registration should be IMyService");
        Assert.That(registrations[0].Lifetime.ToString(), Does.Contain("Singleton"), "AddSingleton should map to Singleton lifetime");
        Assert.That(registrations[1].ServiceType.ToString(), Does.Contain("IOrderService"), "second registration should be IOrderService");
        Assert.That(registrations[1].Lifetime.ToString(), Does.Contain("Scoped"), "AddScoped should map to Scoped lifetime");
    }

    [Test]
    public async Task FindDiRegistrations_EmptyFilePath_ReturnsRegistrations()
    {
        const string source = @"
using Microsoft.Extensions.DependencyInjection;
public static class ServiceExtensions
{
    public static void Register(IServiceCollection services)
    {
        services.AddSingleton<IFoo, Foo>();
    }
}";
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("ServiceExtensions.cs", source)]));
        var registrations = await _engine.FindDiRegistrationsAsync(filePath: "");
        Assert.That(registrations, Is.Not.Empty, "an empty filePath should mean no file filter and keep the registrations");
    }
}

[TestFixture]
[Category("StructuralRefactoringEngine")] // sentinel:auto-category
public class GranularRefactoringEngineTests
{
    private FakeWorkspaceManager _mgr = null!;
    [SetUp]
    public void SetUp()
    {
        _mgr = FakeWorkspaceManager.ReadWrite();
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Other.cs", "public class Other {}")]));
    }

    [TearDown]
    public void TearDown()
    {
        _mgr?.Dispose();
    }
    [Test]
    public async Task InlineField_MissingFile_ThrowsNotFound()
    {
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await TestEnginesAdvanced.StructuralRefactoringEngine(_mgr).InlineFieldAsync("NoSuchFile.cs", "_field"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task InlineField_FieldNotFound_ThrowsNotFound()
    {
        const string source = @"
public class MyClass
{
    private int _count = 0;
    public int GetCount() => _count;
}";
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("MyClass.cs", source)]));
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await TestEnginesAdvanced.StructuralRefactoringEngine(_mgr).InlineFieldAsync("MyClass.cs", "_nonexistent"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(ex.Message, Does.Contain("Field '_nonexistent' not found"));
    }

    [Test]
    public async Task InlineField_SingleUsePrivateField_InlinesValue()
    {
        const string source = @"
public class Calc
{
    private int _factor = 2;
    public int Double(int x) => x * _factor;
}";
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Calc.cs", source)]));
        var result = await TestEnginesAdvanced.StructuralRefactoringEngine(_mgr).InlineFieldAsync("Calc.cs", "_factor");
        Assert.That(result.UpdatedText, Does.Not.StartWith("// ERROR:"), "valid field should not return error comment");
        Assert.That(result.UpdatedText, Does.Contain("2"), "inlined value should appear in output");
    }
}

[TestFixture]
[Category("HealthOrchestrationEngine")] // sentinel:auto-category
public class HealthOrchestrationEngineTests
{
    private FakeWorkspaceManager _mgr = null!;
    private HealthOrchestrationEngine _engine = null!;
    [SetUp]
    public void SetUp()
    {
        _mgr = FakeWorkspaceManager.ReadWrite();
        _engine = TestToolsAdvanced.Create<HealthOrchestrationEngine>(_mgr);
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Other.cs", "public class Other {}")]));
    }

    [TearDown]
    public void TearDown()
    {
        _mgr?.Dispose();
    }
    [Test]
    public async Task GenerateHealthReport_MinimalSolution_ReturnsReport()
    {
        var report = await _engine.GenerateComprehensiveHealthReportAsync();
        Assert.That(report, Is.Not.Null, "health check should return a non-null report");
        // The engine adds a project summary only for a project with at least one issue, and this solution has none.
        Assert.That(report.ProjectSummaries, Is.Empty);
        Assert.That(report.HasMoreData, Is.False, "minimal solution should not report more data");
    }

    [Test]
    public async Task GenerateHealthReport_ReportCarriesOneStatusItem()
    {
        var report = await _engine.GenerateComprehensiveHealthReportAsync();
        Assert.That(report.OtherData?.Select(item => item.Source), Is.EqualTo(new[] { OtherDataItem.Sources.ComprehensiveHealth }));
    }

    [Test]
    public async Task GenerateHealthReport_TotalIssues_IsNonNegative()
    {
        var report = await _engine.GenerateComprehensiveHealthReportAsync();
        Assert.That(report.TotalIssues, Is.EqualTo(0), "minimal solution with no planted issues should report zero issues");
    }

    [Test]
    public async Task GenerateHealthReport_ProjectScope_CountsAsyncVoidMethod()
    {
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Bad.cs", "public class Bad { public async void Run() { await System.Threading.Tasks.Task.Delay(1); } }"), ("Other.cs", "public class Other {}")]));
        var report = await _engine.GenerateComprehensiveHealthReportAsync(engines: [HealthEngineType.Safety]);
        var asyncVoid = report.TotalIssuesByCategory.SingleOrDefault(c => c.Category == "AsyncVoidUsage");
        Assert.That(asyncVoid, Is.Not.Null, "project-scope Safety run should report an AsyncVoidUsage category for the async void method");
        Assert.That(asyncVoid!.Count, Is.EqualTo(1), "exactly one async void method is planted");
    }

    [Test]
    public async Task GenerateHealthReport_FileScope_CountsAsyncVoidMethod()
    {
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Bad.cs", "public class Bad { public async void Run() { await System.Threading.Tasks.Task.Delay(1); } }"), ("Other.cs", "public class Other {}")]));
        var report = await _engine.GenerateComprehensiveHealthReportAsync(engines: [HealthEngineType.Safety], filePath: "Bad.cs");
        var asyncVoid = report.TotalIssuesByCategory.SingleOrDefault(c => c.Category == "AsyncVoidUsage");
        Assert.That(asyncVoid, Is.Not.Null, "file-scope Safety run on Bad.cs should report an AsyncVoidUsage category");
        Assert.That(asyncVoid!.Count, Is.EqualTo(1), "exactly one async void method is planted in Bad.cs");
    }

    [Test]
    public async Task GenerateHealthReport_FileScope_OtherFile_NoAsyncVoid()
    {
        _mgr.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Bad.cs", "public class Bad { public async void Run() { await System.Threading.Tasks.Task.Delay(1); } }"), ("Other.cs", "public class Other {}")]));
        var report = await _engine.GenerateComprehensiveHealthReportAsync(engines: [HealthEngineType.Safety], filePath: "Other.cs");
        Assert.That(report.TotalIssuesByCategory.Any(c => c.Category == "AsyncVoidUsage"), Is.False, "Other.cs has no async void method, so no AsyncVoidUsage category should appear");
    }
}