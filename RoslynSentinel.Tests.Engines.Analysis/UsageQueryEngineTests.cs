using RoslynSentinel.Common.WorkspaceManagement;

#pragma warning disable CS8618

using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Engines.Analysis;

[TestFixture]
[Category("UsageQueryEngine")] // sentinel:auto-category
public class UsageQueryEngineTests
{
    private IWorkspaceManager _workspaceManager;
    private UsageQueryEngine _usageQueryEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _usageQueryEngine = TestEngines.UsageQueryEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // ══════════════════════════════════════════════════════════════
    // ScanThrowSitesAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    [Category("ThrowSiteInfo")] // sentinel:auto-category
    public async Task FindAllThrowSites_DetectsThrowStatement()
    {
        SetSource(@"
public class MyService
{
    public void DoWork(string s)
    {
        throw new ArgumentNullException(""s"");
    }
}", "MyService.cs");

        var results = await _usageQueryEngine.ScanThrowSitesAsync();

        Assert.That(results, Is.Not.Null);
        Assert.That(results.Count, Is.GreaterThanOrEqualTo(1));
        var finding = results.First();
        Assert.That(finding.ExceptionType, Does.Contain("ArgumentNullException"));
        Assert.That(finding.ContainingMethod, Is.EqualTo("DoWork"));
        Assert.That(finding.IsInCatch, Is.False);
    }

    [Test]
    [Category("ThrowSiteInfo")] // sentinel:auto-category
    public async Task FindAllThrowSites_FiltersByExceptionType()
    {
        SetSource(@"
public class MyService
{
    public void A() { throw new ArgumentNullException(""x""); }
    public void B() { throw new InvalidOperationException(""bad state""); }
}");

        var results = await _usageQueryEngine.ScanThrowSitesAsync(exceptionType: "ArgumentNull");

        Assert.That(results.Count, Is.EqualTo(1));
        Assert.That(results[0].ExceptionType, Does.Contain("ArgumentNull"));
    }

    [Test]
    [Category("ThrowSiteInfo")] // sentinel:auto-category
    public async Task FindAllThrowSites_ExtractsMessageLiteral()
    {
        SetSource(@"
public class MyService
{
    public void Validate(string s)
    {
        throw new ArgumentException(""Value cannot be empty"");
    }
}");

        var results = await _usageQueryEngine.ScanThrowSitesAsync();

        Assert.That(results.Count, Is.EqualTo(1));
        Assert.That(results[0].MessageLiteral, Is.EqualTo("Value cannot be empty"));
    }

    [Test]
    [Category("ThrowSiteInfo")] // sentinel:auto-category
    public async Task FindAllThrowSites_DetectsThrowInsideCatch()
    {
        SetSource(@"
public class MyService
{
    public void Run()
    {
        try { }
        catch (Exception ex)
        {
            throw new InvalidOperationException(""wrapped"", ex);
        }
    }
}");

        var results = await _usageQueryEngine.ScanThrowSitesAsync();

        Assert.That(results.Count, Is.GreaterThanOrEqualTo(1));
        Assert.That(results.Any(r => r.IsInCatch), Is.True);
    }

    [Test]
    public async Task FindAllThrowSites_SkipsBareRethrow()
    {
        SetSource(@"
public class MyService
{
    public void Run()
    {
        try { }
        catch
        {
            throw; // bare rethrow - should be skipped
        }
    }
}");

        var results = await _usageQueryEngine.ScanThrowSitesAsync();

        // Bare rethrows should not be included
        Assert.That(results.Count, Is.Zero);
    }

    [Test]
    public async Task FindAllThrowSites_EmptyWhenNoThrows()
    {
        SetSource(@"
public class MyService
{
    public int Add(int a, int b) => a + b;
}");

        var results = await _usageQueryEngine.ScanThrowSitesAsync();

        Assert.That(results, Is.Empty);
    }

    // ══════════════════════════════════════════════════════════════
    // FindObjectCreationSitesAsync
    // ══════════════════════════════════════════════════════════════

    [Test]
    [Category("ObjectCreationSite")] // sentinel:auto-category
    public async Task FindObjectCreationSites_FindsExplicitCreation()
    {
        SetSource(@"
public class MyRepo { }
public class Service
{
    public void Load()
    {
        var repo = new MyRepo();
    }
}");

        var results = await _usageQueryEngine.FindObjectCreationSitesAsync("MyRepo");

        Assert.That(results.Count, Is.EqualTo(1));
        Assert.That(results[0].TypeName, Does.Contain("MyRepo"));
        Assert.That(results[0].ContainingMethod, Is.EqualTo("Load"));
    }

    [Test]
    public async Task FindObjectCreationSites_NoMatchReturnsEmpty()
    {
        SetSource(@"
public class Service
{
    public void Load()
    {
        var list = new System.Collections.Generic.List<int>();
    }
}");

        var results = await _usageQueryEngine.FindObjectCreationSitesAsync("MyRepo");

        Assert.That(results, Is.Empty);
    }

    [Test]
    [Category("ObjectCreationSite")] // sentinel:auto-category
    public async Task FindObjectCreationSites_CountsArguments()
    {
        SetSource(@"
public class Dto { public Dto(int a, string b) { } }
public class Service
{
    void Create() { var d = new Dto(1, ""x""); }
}");

        var results = await _usageQueryEngine.FindObjectCreationSitesAsync("Dto");

        Assert.That(results.Count, Is.EqualTo(1));
        Assert.That(results[0].ArgumentCount, Is.EqualTo(2));
    }

    [Test]
    public async Task FindObjectCreationSites_IsCaseInsensitive()
    {
        SetSource(@"
public class MyDto { }
public class Service
{
    void Create() { var d = new MyDto(); }
}");

        var results = await _usageQueryEngine.FindObjectCreationSitesAsync("mydto");

        Assert.That(results.Count, Is.EqualTo(1));
    }
}
