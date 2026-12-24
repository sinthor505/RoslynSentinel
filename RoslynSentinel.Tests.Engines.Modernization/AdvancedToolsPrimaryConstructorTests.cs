using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Engines.Modernization;

[TestFixture]
public class AdvancedToolsPrimaryConstructorTests
{
    private IWorkspaceManager _workspaceManager = null!;
    private SyntaxUpgradeEngine _syntaxUpgradeEngine = null!;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _syntaxUpgradeEngine = TestEngines.SyntaxUpgradeEngine(_workspaceManager, TestEngines.SentinelConfiguration());
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();
    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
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
}
