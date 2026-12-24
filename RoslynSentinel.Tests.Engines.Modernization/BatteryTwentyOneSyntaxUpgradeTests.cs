// Battery #21 -> SyntaxUpgradeEngine tests
// Tests the engine in-memory via TestSolutionBuilder.
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Modernization;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests.Engines.Modernization;

[TestFixture]
public class BatteryTwentyOneSyntaxUpgradeTests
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
    public void TearDown()
    {
        _workspaceManager?.Dispose();
    }
    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // --- AddBraces (via SyntaxUpgradeEngine) ---
    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task AddBraces_FileWithBracelessStatements_ReturnsUpdatedSource()
    {
        const string src = "public class C { void M() { if (true) Console.WriteLine(\"x\"); } }";
        SetSource(src, "C.cs");
        var result = await _syntaxUpgradeEngine.AddBracesAsync("C.cs");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Match(@"if \(true\)\s*\{"));
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task AddBraces_NonExistentFile_ThrowsNotFound()
    {
        SetSource("public class C {}", "Test.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _syntaxUpgradeEngine.AddBracesAsync("NonExistent.cs"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    // --- UpgradePatternMatching (via SyntaxUpgradeEngine) ---
    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UpgradePatternMatching_ValidFile_ReturnsSource()
    {
        const string src = "public class C { public int M(object o) { if (o is string) { var s = (string)o; return s.Length; } return 0; } }";
        SetSource(src, "Test.cs");
        var result = await _syntaxUpgradeEngine.UpgradePatternMatchingAsync("Test.cs");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("is string s"));
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UpgradePatternMatching_NonExistentFile_ThrowsNotFound()
    {
        SetSource("public class C {}", "Test.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _syntaxUpgradeEngine.UpgradePatternMatchingAsync("NonExistent.cs"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    // --- UseFieldBackedProperties (via SyntaxUpgradeEngine) ---
    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UseFieldBackedProperties_ValidFile_ReturnsSource()
    {
        const string src = "public class C { private int _count; public int Count { get => _count; set => _count = value; } }";
        SetSource(src, "Test.cs");
        var result = await _syntaxUpgradeEngine.UseFieldBackedPropertiesAsync("Test.cs");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Not.Contain("_count"));
        Assert.That(result.UpdatedText, Does.Match(@"int Count\s*\{\s*get;\s*set;\s*\}"));
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UseFieldBackedProperties_MissingFile_ThrowsNotFound()
    {
        SetSource("public class C {}", "Test.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _syntaxUpgradeEngine.UseFieldBackedPropertiesAsync("NonExistent.cs"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    // --- UpgradeToModernGuards (via SyntaxUpgradeEngine) ---
    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UpgradeToModernGuards_ValidFile_ReturnsSource()
    {
        const string src = "public class C { public void M(string s) { if (s == null) throw new ArgumentNullException(nameof(s)); } }";
        SetSource(src, "Test.cs");
        var result = await _syntaxUpgradeEngine.UpgradeToModernGuardsAsync("Test.cs");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("ThrowIfNull"));
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UpgradeToModernGuards_NonExistentFile_ThrowsNotFound()
    {
        SetSource("public class C {}", "Test.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _syntaxUpgradeEngine.UpgradeToModernGuardsAsync("NonExistent.cs"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    // --- ConvertSwitchToExpression (via SyntaxUpgradeEngine) ---
    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task ConvertSwitchToExpression_FileWithSwitch_ReturnsSource()
    {
        const string src = "namespace TestProj; public class C { public string UpdateStatus(int s) { switch (s) { case 1: return \"a\"; default: return \"b\"; } } }";
        SetSource(src, "Test.cs");
        var result = await _syntaxUpgradeEngine.ConvertSwitchToExpressionAsync("Test.cs", "UpdateStatus");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("switch"));
        Assert.That(result.UpdatedText, Does.Not.Contain("switch (s)"));
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task ConvertSwitchToExpression_NonExistentFile_ThrowsNotFound()
    {
        SetSource("public class C {}", "Test.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _syntaxUpgradeEngine.ConvertSwitchToExpressionAsync("NonExistent.cs", "M"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    // --- CleanupImplicitSpans (via SyntaxUpgradeEngine) ---
    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task CleanupImplicitSpans_ValidFile_ReturnsSource()
    {
        SetSource("using System; public class C { static void N(ReadOnlySpan<byte> s) { } public void M(byte[] data) => N(data.AsSpan()); }", "Test.cs");
        var result = await _syntaxUpgradeEngine.CleanupImplicitSpansAsync("Test.cs");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("=> N(data);"));
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task CleanupImplicitSpans_NonExistentFile_ThrowsNotFound()
    {
        SetSource("public class C {}", "Test.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _syntaxUpgradeEngine.CleanupImplicitSpansAsync("NonExistent.cs"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    // --- UpgradeToPrimaryConstructor (via SyntaxUpgradeEngine) ---
    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UpgradeToPrimaryConstructor_SimpleClass_ReturnsSource()
    {
        const string src = @"namespace TestProj;
public class Service
{
    private readonly string _name;
    public Service(string name) { _name = name; }
    public string GetName() => _name;
}";
        SetSource(src, "Service.cs");
        var result = await _syntaxUpgradeEngine.UpgradeToPrimaryConstructorAsync("Service.cs", "Service");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("public class Service(string name)"));
        Assert.That(result.UpdatedText, Does.Contain("public string GetName() => name;"));
        Assert.That(result.UpdatedText, Does.Not.Contain("_name"));
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UpgradeToPrimaryConstructor_MissingFile_ThrowsNotFound()
    {
        SetSource("public class C {}", "Test.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _syntaxUpgradeEngine.UpgradeToPrimaryConstructorAsync("NonExistent.cs", "Service"));
        Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    // --- UseExceptionExpressions (via SyntaxUpgradeEngine) ---
    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UseExceptionExpressions_MethodWithGuard_ReturnsSource()
    {
        const string src = @"namespace TestProj;
public class Validator
{
    public void Check(string s)
    {
        if (s == null) throw new ArgumentNullException(nameof(s));
    }
}";
        SetSource(src, "Validator.cs");
        var result = await _syntaxUpgradeEngine.UseExceptionExpressionsAsync("Validator.cs", "Check");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("ThrowIfNull"));
    }

    [Test]
    [Category("SyntaxUpgradeEngine")] // sentinel:auto-category
    public async Task UseExceptionExpressions_NonExistentFile_ThrowsNotFound()
    {
        SetSource("public class C {}", "Test.cs");
        var ex = await Assert.ThrowsAsync<NotFoundException>(async () => await _syntaxUpgradeEngine.UseExceptionExpressionsAsync("NonExistent.cs", "M"));
        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }
}
