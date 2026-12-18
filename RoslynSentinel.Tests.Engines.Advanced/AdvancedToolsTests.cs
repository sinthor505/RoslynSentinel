using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;

#pragma warning disable CS8618
using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
public class AdvancedToolsTests
{
    private IWorkspaceManager _workspaceManager;
    private AsyncAnalysisEngine _asyncSafetyEngine;
    private SyntaxUpgradeEngine _syntaxUpgradeEngine;
    private AsyncOptimizationEngine _asyncOptimizationEngine;
    private AdvancedRefactoringEngine _advancedRefactoringEngine;
    private SentinelConfiguration _config;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        var provider = RoslynSentinel.Tests.Support.Advanced.TestToolsAdvanced.ToolContainer(_workspaceManager);
        _asyncSafetyEngine = provider.GetRequiredService<AsyncAnalysisEngine>();
        _config = provider.GetRequiredService<SentinelConfiguration>();
        _syntaxUpgradeEngine = provider.GetRequiredService<SyntaxUpgradeEngine>();
        _asyncOptimizationEngine = provider.GetRequiredService<AsyncOptimizationEngine>();
        _advancedRefactoringEngine = provider.GetRequiredService<AdvancedRefactoringEngine>();
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();
    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // ===== Tool 1: DetectValueTaskMisuse =====
    [Test]
    [Category("AsyncAnalysisEngine")] // sentinel:auto-category
    public async Task DetectValueTaskMisuse_FlagsDoubleAwait()
    {
        SetSource(@"
using System.Threading.Tasks;
public class C {
    public async Task M() {
        var vt = GetVT();
        await vt;
        await vt;
    }
    ValueTask GetVT() => ValueTask.CompletedTask;
}", "C.cs");
        var reports = await _asyncSafetyEngine.DetectValueTaskMisuseAsync("C.cs");
        Assert.That(reports, Is.Not.Empty);
        Assert.That(reports.Any(r => r.Reason.Contains("awaited more than once")), Is.True);
    }

    [Test]
    [Category("AsyncAnalysisEngine")] // sentinel:auto-category
    public async Task DetectValueTaskMisuse_FlagsStoredAndDeferred()
    {
        SetSource(@"
using System.Threading.Tasks;
public class C {
    public async Task M() {
        var vt = GetVT();
        DoSomethingElse();
        await vt;
    }
    ValueTask GetVT() => ValueTask.CompletedTask;
    void DoSomethingElse() {}
}", "C.cs");
        var reports = await _asyncSafetyEngine.DetectValueTaskMisuseAsync("C.cs");
        Assert.That(reports, Is.Not.Empty);
        Assert.That(reports.Any(r => r.Reason.Contains("deferred") || r.Reason.Contains("intervening")), Is.True);
    }

    [Test]
    [Category("AsyncAnalysisEngine")] // sentinel:auto-category
    public async Task DetectValueTaskMisuse_DoesNotFlagImmediateAwait()
    {
        SetSource(@"
using System.Threading.Tasks;
public class C {
    public async Task M() {
        await GetVT();
    }
    ValueTask GetVT() => ValueTask.CompletedTask;
}", "C.cs");
        var reports = await _asyncSafetyEngine.DetectValueTaskMisuseAsync("C.cs");
        // Immediate await (no stored variable) should not trigger stored-and-deferred or double-await
        Assert.That(reports.Any(r => r.Reason.Contains("awaited more than once") || r.Reason.Contains("deferred")), Is.False); SetSource("using System.Threading.Tasks; public class C { public async Task M() { var vt = GetVT(); await vt; await vt; } ValueTask GetVT() => ValueTask.CompletedTask; }", "C.cs"); var positive = await _asyncSafetyEngine.DetectValueTaskMisuseAsync("C.cs"); Assert.That(positive.Any(r => r.Reason.Contains("awaited more than once") || r.Reason.Contains("deferred")), Is.True);
    }

    // ===== Tool 2: UpgradeToPrimaryConstructor =====
    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UpgradeToPrimaryConstructor_ConvertsPureAssignmentCtor()
    {
        SetSource(@"
public interface IRepo { void Save(); }
public class MyService {
    private readonly IRepo _repo;
    public MyService(IRepo repo) { _repo = repo; }
    public void Do() { _repo.Save(); }
}", "MyService.cs");
        var result = await _syntaxUpgradeEngine.UpgradeToPrimaryConstructorAsync("MyService.cs", "MyService");
        Assert.That(result.UpdatedText, Does.Contain("MyService(IRepo repo)"));
        Assert.That(result.UpdatedText, Does.Contain("repo.Save()"));
        Assert.That(result.UpdatedText, Does.Not.Contain("private readonly IRepo _repo"));
        Assert.That(result.UpdatedText, Does.Not.Contain("public MyService(IRepo repo)"));
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UpgradeToPrimaryConstructor_RefusesCtorWithNonAssignmentLogic()
    {
        SetSource(@"
public interface IRepo { void Save(); void Init(); }
public class MyService {
    private readonly IRepo _repo;
    public MyService(IRepo repo) { _repo = repo; _repo.Init(); }
    public void Do() { _repo.Save(); }
}", "MyService.cs");
        var ex = await Assert.ThrowsAsync<TargetIneligibleException>(async () => await _syntaxUpgradeEngine.UpgradeToPrimaryConstructorAsync("MyService.cs", "MyService"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UpgradeToPrimaryConstructor_MultipleFields()
    {
        SetSource(@"
public interface IRepo {}
public interface ILogger {}
public class MyService {
    private readonly IRepo _repo;
    private readonly ILogger _logger;
    public MyService(IRepo repo, ILogger logger) { _repo = repo; _logger = logger; }
    public void Do() { var r = _repo; var l = _logger; }
}", "MyService.cs");
        var result = await _syntaxUpgradeEngine.UpgradeToPrimaryConstructorAsync("MyService.cs", "MyService");
        Assert.That(result.UpdatedText, Does.Contain("MyService(IRepo repo, ILogger logger)"));
        Assert.That(result.UpdatedText, Does.Not.Contain("_repo"));
        Assert.That(result.UpdatedText, Does.Not.Contain("_logger"));
    }

    // ===== Tool 3: AddCancellationTokenToMethod =====
    [Test]
    [Category("AsyncOptimizationEngine")] // sentinel:auto-category
    public async Task AddCancellationTokenToMethod_AddsParameterToMethod()
    {
        SetSource(@"
using System.Threading.Tasks;
public class C {
    public async Task GetData() {
        var x = 1;
    }
}", "C.cs");
        var result = await _asyncOptimizationEngine.AddCancellationTokenToMethodAsync("C.cs", "GetData");
        Assert.That(result.UpdatedText, Does.Contain("CancellationToken cancellationToken"));
    }

    [Test]
    [Category("AsyncOptimizationEngine")] // sentinel:auto-category
    public async Task AddCancellationTokenToMethod_DoesNotAddIfAlreadyPresent()
    {
        SetSource(@"
using System.Threading;
using System.Threading.Tasks;
public class C {
    public async Task GetData(CancellationToken cancellationToken = default) {
        var x = 1;
    }
}", "C.cs");
        var result = await _asyncOptimizationEngine.AddCancellationTokenToMethodAsync("C.cs", "GetData");
        // Should return unchanged (not add a second CancellationToken)
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.AlreadyInTargetState));
        Assert.That(result.UpdatedText, Does.Contain("GetData(CancellationToken cancellationToken = default)"));
    }

    [Test]
    [Category("AsyncOptimizationEngine")] // sentinel:auto-category
    public async Task AddCancellationTokenToMethod_PropagatesViaSyntacticHeuristic()
    {
        SetSource(@"
using System.Threading.Tasks;
public class C {
    private readonly IRepo _repo;
    public async Task GetData() {
        var x = await _repo.GetAllAsync();
    }
}
public interface IRepo {
    Task<int> GetAllAsync();
    Task<int> GetAllAsync(System.Threading.CancellationToken ct);
}", "C.cs");
        var result = await _asyncOptimizationEngine.AddCancellationTokenToMethodAsync("C.cs", "GetData");
        // Parameter should be added
        Assert.That(result.UpdatedText, Does.Contain("CancellationToken cancellationToken"));
        // Semantic model finds CT overload on IRepo -> should propagate
        Assert.That(result.UpdatedText, Does.Contain("GetAllAsync(cancellationToken)"));
    }

    // ===== Tool 4: SyncInterfaceToImplementation =====
    [Test]
    [Category("AdvancedRefactoringEngine")] // sentinel:auto-category
    public async Task SyncInterfaceToImplementation_AddsMissingMethod()
    {
        SetSource(@"
public interface IService { void DoA(); }
public class Service : IService { 
    public void DoA() {}
    public void DoB() {}
}", "Service.cs");
        var result = await _advancedRefactoringEngine.SyncInterfaceToImplementationAsync("Service.cs", "Service", "IService");
        Assert.That(result.UpdatedText, Does.Match(@"interface IService\s*\{[^}]*void DoB\(\);"));
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
    }

    [Test]
    [Category("AdvancedRefactoringEngine")] // sentinel:auto-category
    public async Task SyncInterfaceToImplementation_NoChangeWhenUpToDate()
    {
        SetSource(@"
public interface IService { void DoA(); void DoB(); }
public class Service : IService { 
    public void DoA() {}
    public void DoB() {}
}", "Service.cs");
        var result = await _advancedRefactoringEngine.SyncInterfaceToImplementationAsync("Service.cs", "Service", "IService");
        // No new members should have been added -> both already present
        // Count occurrences of DoB in interface section
        Assert.That(result.UpdatedText, Does.Not.Contain("// Interface not found"));
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.AlreadyInTargetState));
    }

    [Test]
    [Category("AdvancedRefactoringEngine")] // sentinel:auto-category
    public async Task SyncInterfaceToImplementation_AddsMissingProperty()
    {
        SetSource(@"
public interface IService { void DoA(); }
public class Service : IService { 
    public void DoA() {}
    public string Name { get; set; }
}", "Service.cs");
        var result = await _advancedRefactoringEngine.SyncInterfaceToImplementationAsync("Service.cs", "Service", "IService");
        Assert.That(result.UpdatedText, Does.Match(@"interface IService\s*\{[^}]*\bName\b"));
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
    }

    [Test]
    [Category("AdvancedRefactoringEngine")] // sentinel:auto-category
    public async Task SyncInterfaceToImplementation_AllmanStyleSignatureWithComment_IsAcceptedAndOutputIsAllCrLf()
    {
        // The reused return type, parameter list and constraint clause carry the class member's own line breaks,
        // indentation and a comment. They must be stripped (StripAllTrivia) before they are reused in
        // the generated interface member. The CRLF check at the end is a plain all-CRLF output check; the later
        // whole-text format step re-normalizes line endings, so it does not prove any eol plumbing of its own.
        var source = string.Join("\r\n", new[]
        {
            "public interface IService { void DoA(); }",
            "public class Service : IService",
            "{",
            "    public void DoA() { }",
            "    public string Find<T>(",
            "        int id, // the identifier",
            "        T hint)",
            "        where T : class",
            "    {",
            "        return null;",
            "    }",
            "    public int Count",
            "    {",
            "        get;",
            "        set;",
            "    }",
            "}",
        });
        SetSource(source, "Service.cs");

        var result = await _advancedRefactoringEngine.SyncInterfaceToImplementationAsync("Service.cs", "Service", "IService");

        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        var interfaceText = result.UpdatedText[..result.UpdatedText.IndexOf("public class Service", StringComparison.Ordinal)];
        Assert.That(interfaceText, Does.Contain("Find<T>(int id, T hint)"));
        Assert.That(interfaceText, Does.Contain("where T : class"));
        Assert.That(interfaceText, Does.Contain("int Count { get; set; }"));
        Assert.That(interfaceText, Does.Not.Contain("the identifier"), "A comment inside a reused signature is not carried onto the interface member.");
        Assert.That(System.Text.RegularExpressions.Regex.IsMatch(result.UpdatedText, "(?<!\r)\n"), Is.False, "Every line ending must stay CRLF.");
    }

    // ===== Tool 5: IntroduceParameterObjectTool =====
    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task IntroduceParameterObject_CreatesRecord()
    {
        SetSource(@"
public class C {
    public void CreateUser(string name, string email, int age) {
        var n = name;
        var e = email;
        var a = age;
    }
}", "C.cs");
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).IntroduceParameterObjectAsync("C.cs", "CreateUser");
        Assert.That(result.UpdatedText, Does.Contain("record CreateUserParameters"));
        Assert.That(result.UpdatedText, Does.Contain("request"));
        Assert.That(result.UpdatedText, Does.Contain("request.Name"));
    }

    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task IntroduceParameterObject_RespectsSpecifiedParamNames()
    {
        SetSource(@"
public class C {
    public void CreateUser(string name, string email, int age) {
        var n = name;
        var e = email;
        var a = age;
    }
}", "C.cs");
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).IntroduceParameterObjectAsync("C.cs", "CreateUser", "UserNameEmail", new[] { "name", "email" });
        Assert.That(result.UpdatedText, Does.Contain("record UserNameEmail"));
        // age should remain as a separate parameter
        Assert.That(result.UpdatedText, Does.Contain("int age"));
    }

    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task IntroduceParameterObject_IncludesTodoComment()
    {
        SetSource(@"
public class C {
    public void Process(string input, int count) {
        var x = input;
        var y = count;
    }
}", "C.cs");
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).IntroduceParameterObjectAsync("C.cs", "Process");
        // Record should be emitted and params rewritten
        Assert.That(result.UpdatedText, Does.Contain("record ProcessParameters"));
        Assert.That(result.UpdatedText, Does.Contain("ProcessParameters request"));
        Assert.That(result.UpdatedText, Does.Contain("request.Input") | Does.Contain("request.Count"));
        Assert.That(result.UpdatedText, Does.Contain("// TODO: Update call sites to use ProcessParameters"));
        Assert.That(result.Message, Is.EqualTo("Introduced parameter object 'ProcessParameters'."));
    }
}