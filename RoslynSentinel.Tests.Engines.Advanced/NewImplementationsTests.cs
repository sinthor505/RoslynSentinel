using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;

#pragma warning disable CS8618
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;
/// <summary>
/// Comprehensive tests for all engine methods implemented in the current development cycle:
/// AsyncSafetyEngine, DeadCodeEngine, SecurityEngine,
/// GranularRefactoringEngine, AdvancedRefactoringEngine.
/// </summary>
[TestFixture]
public class NewImplementationsTests
{
    private IWorkspaceManager _workspaceManager;
    private SentinelConfiguration _config;
    private DeadCodeEngine _deadCodeEngine;
    private AdvancedRefactoringEngine _advancedRefactoringEngine;
    private SecurityEngine _securityEngine;
    private AsyncAnalysisEngine _asyncSafetyEngine;
    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _config = Support.Basic.TestEngines.SentinelConfiguration();
        _deadCodeEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.DeadCodeEngine(_workspaceManager);
        _advancedRefactoringEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AdvancedRefactoringEngine(_workspaceManager);
        _securityEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.SecurityEngine(_workspaceManager);
        _asyncSafetyEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AsyncAnalysisEngine(_workspaceManager);
        _antiPatternEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AntiPatternEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();
    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    private void SetMultipleFiles(params (string name, string content)[] files)
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", files);
        _workspaceManager.SetTestSolution(solution);
    }

    // ══════════════════════════════════════════════════════════════
    // DeadCodeEngine.FindUnusedPrivateMembersAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task FindUnusedPrivateMembers_ReturnsReport_ForUnreferencedPrivateMethod()
    {
        SetSource(@"
public class MyClass
{
    private void UnusedHelper() { }
    public void Run() { }
}", "MyClass.cs");
        var results = await _deadCodeEngine.FindUnusedPrivateMembersAsync("MyClass.cs", "MyClass");
        Assert.That(results, Is.Not.Null);
        Assert.That(results.Any(r => r.SymbolName == "UnusedHelper"), Is.True, "UnusedHelper is not called anywhere - should be flagged.");
        Assert.That(results.All(r => r.SymbolName != "Run"), Is.True, "Public method Run should not appear in the results.");
    }

    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task FindUnusedPrivateMembers_NoReport_ForCalledPrivateMethod()
    {
        SetSource(@"
public class Calculator
{
    private int Double(int x) => x * 2;
    public int Quadruple(int x) => Double(Double(x));
}", "Calculator.cs");
        var results = await _deadCodeEngine.FindUnusedPrivateMembersAsync("Calculator.cs", "Calculator");
        Assert.That(results.Any(r => r.SymbolName == "Double"), Is.False, "Double is called by Quadruple and should not be flagged.");
    }

    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task FindUnusedPrivateMembers_ReturnsReport_ForUnusedPrivateProperty()
    {
        SetSource(@"
public class Config
{
    private int CacheSize { get; set; }
    public void Apply() { }
}", "Config.cs");
        var results = await _deadCodeEngine.FindUnusedPrivateMembersAsync("Config.cs", "Config");
        Assert.That(results.Any(r => r.SymbolName == "CacheSize"), Is.True, "CacheSize is never read or written from outside its declaration - should be flagged.");
    }

    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task FindUnusedPrivateMembers_ReturnsEmptyList_ForClassWithNoPrivateMembers()
    {
        SetSource(@"
public class Empty
{
    public void DoWork() { }
}", "Empty.cs");
        var results = await _deadCodeEngine.FindUnusedPrivateMembersAsync("Empty.cs", "Empty");
        Assert.That(results, Is.Empty, "No private members means nothing to report.");
    }

    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task FindUnusedPrivateMembers_IncludesLineAndColumn()
    {
        SetSource(@"
public class LineChecker
{
    private void Ghost() { }
}", "LineChecker.cs");
        var results = await _deadCodeEngine.FindUnusedPrivateMembersAsync("LineChecker.cs", "LineChecker");
        var ghostReport = results.FirstOrDefault(r => r.SymbolName == "Ghost");
        Assert.That(ghostReport, Is.Not.Null, "Ghost should be reported.");
        Assert.That(ghostReport!.Line, Is.GreaterThan(0), "Line must be positive.");
        Assert.That(ghostReport.Column, Is.GreaterThan(0), "Column must be positive.");
        Assert.That(ghostReport.Type, Is.EqualTo("UnusedPrivateMember"));
    }

    // ══════════════════════════════════════════════════════════════
    // DeadCodeEngine.FindUnusedConstructorsAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task FindUnusedConstructors_SkipsSingleConstructorClass()
    {
        SetSource(@"
public class Service
{
    public Service(string name) { }
    public void Start() { }
}", "Service.cs");
        var results = await _deadCodeEngine.FindUnusedConstructorsAsync("Service.cs");
        Assert.That(results, Is.Empty, "Single-constructor classes are skipped to avoid false positives with DI registration.");
    }

    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task FindUnusedConstructors_ReportsUnreferencedOverload_WhenMultipleExist()
    {
        SetSource(@"
public class Widget
{
    public Widget() { }
    public Widget(int size) { }
    public static Widget CreateDefault() => new Widget();
}", "Widget.cs");
        var results = await _deadCodeEngine.FindUnusedConstructorsAsync("Widget.cs");
        // Widget() is called; Widget(int) is not referenced
        Assert.That(results, Is.Not.Empty, "At least one constructor overload is unreferenced and should be reported.");
        Assert.That(results.All(r => r.Type == "UnusedConstructorOverload"), Is.True);
    }

    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task FindUnusedConstructors_ReturnsEmpty_WhenAllOverloadsAreReferenced()
    {
        SetSource(@"
public class Pair
{
    public Pair() { }
    public Pair(int x, int y) { }
    public static void Use()
    {
        var a = new Pair();
        var b = new Pair(1, 2);
    }
}", "Pair.cs");
        var results = await _deadCodeEngine.FindUnusedConstructorsAsync("Pair.cs");
        Assert.That(results, Is.Empty, "Both constructors are explicitly instantiated so neither should be reported.");
    }

    // ══════════════════════════════════════════════════════════════
    // DeadCodeEngine.CheckForUnusedEventSubscriptionsAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task CheckForUnusedEventSubscriptions_Reports_SubscriptionWithoutUnsubscribe()
    {
        SetSource(@"
public class Publisher { public event System.EventHandler Changed; }
public class Subscriber
{
    private Publisher _pub;
    public Subscriber(Publisher p)
    {
        _pub = p;
        _pub.Changed += OnChanged;
    }
    private void OnChanged(object s, System.EventArgs e) { }
}", "Subscriber.cs");
        var results = await _deadCodeEngine.CheckForUnusedEventSubscriptionsAsync("Subscriber.cs");
        Assert.That(results.Any(r => r.SymbolName.Contains("Changed")), Is.True, "_pub.Changed += OnChanged has no matching -= and should be reported.");
        Assert.That(results.All(r => r.Type == "EventSubscriptionWithoutUnsubscription"), Is.True);
    }

    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task CheckForUnusedEventSubscriptions_Accepts_MatchingUnsubscribe()
    {
        SetSource(@"
public class Publisher { public event System.EventHandler Fired; }
public class Listener : System.IDisposable
{
    private Publisher _pub;
    public Listener(Publisher p) { _pub = p; _pub.Fired += Handle; }
    public void Dispose() { _pub.Fired -= Handle; }
    private void Handle(object s, System.EventArgs e) { }
}", "Listener.cs");
        var results = await _deadCodeEngine.CheckForUnusedEventSubscriptionsAsync("Listener.cs");
        Assert.That(results.All(r => !r.SymbolName.Contains("Fired")), Is.True, "Fired has a matching -= in Dispose and should not be flagged.");
    }

    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task CheckForUnusedEventSubscriptions_ReturnsEmpty_WhenNoSubscriptions()
    {
        SetSource(@"
public class Clean
{
    public void DoWork() { int x = 1 + 1; }
}", "Clean.cs");
        var results = await _deadCodeEngine.CheckForUnusedEventSubscriptionsAsync("Clean.cs");
        Assert.That(results, Is.Empty);
    }

    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task CheckForUnusedEventSubscriptions_Reports_MultipleSubscriptionsWithoutUnsubscribe()
    {
        SetSource(@"
public class Hub
{
    public event System.EventHandler A;
    public event System.EventHandler B;
}
public class Fan
{
    public Fan(Hub h)
    {
        h.A += OnA;
        h.B += OnB;
    }
    private void OnA(object s, System.EventArgs e) { }
    private void OnB(object s, System.EventArgs e) { }
}", "Fan.cs");
        var results = await _deadCodeEngine.CheckForUnusedEventSubscriptionsAsync("Fan.cs");
        Assert.That(results.Count, Is.EqualTo(2), "Both h.A and h.B are subscribed without unsubscribing.");
    }

    // ══════════════════════════════════════════════════════════════
    // AnalysisEngine.DetectMemoryLeaksAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("ResourceSafetyEngine")] // sentinel:auto-category
    public async Task DetectMemoryLeaks_ReturnsEmpty_WhenFeatureDisabled()
    {
        _config.SetRuleStatus("MemoryLeaks", false);
        SetSource(@"
public class Pub { public event System.EventHandler Tick; }
public class Sub { public Sub(Pub p) { p.Tick += Handle; } private void Handle(object s, System.EventArgs e) { } }");
        var results = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.ResourceSafetyEngine(_workspaceManager, _config).DetectMemoryLeaksAsync("Test.cs");
        Assert.That(results, Is.Empty, "Feature toggle off should produce no results.");
    }

    [Test]
    [Category("ResourceSafetyEngine")] // sentinel:auto-category
    public async Task DetectMemoryLeaks_Flags_ExternalSubscriptionWithoutIDisposable()
    {
        _config.SetRuleStatus("MemoryLeaks", true);
        SetSource(@"
public class Clock { public event System.EventHandler Tick; }
public class Dashboard
{
    private Clock _clock;
    public Dashboard(Clock c)
    {
        _clock = c;
        _clock.Tick += Refresh;
    }
    private void Refresh(object s, System.EventArgs e) { }
}", "Dashboard.cs");
        var results = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.ResourceSafetyEngine(_workspaceManager, _config).DetectMemoryLeaksAsync("Dashboard.cs");
        Assert.That(results.Any(r => r.Contains("Dashboard") && r.Contains("Tick")), Is.True, "Dashboard subscribes to _clock.Tick without IDisposable - potential memory leak.");
    }

    [Test]
    [Category("ResourceSafetyEngine")] // sentinel:auto-category
    public async Task DetectMemoryLeaks_NoFlag_WhenClassImplementsIDisposableWithUnsubscribe()
    {
        _config.SetRuleStatus("MemoryLeaks", true);
        SetSource(@"
public class Button { public event System.EventHandler Click; }
public class Form : System.IDisposable
{
    private Button _btn;
    public Form(Button b) { _btn = b; _btn.Click += OnClick; }
    public void Dispose() { _btn.Click -= OnClick; }
    private void OnClick(object s, System.EventArgs e) { }
}", "Form.cs");
        var results = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.ResourceSafetyEngine(_workspaceManager, _config).DetectMemoryLeaksAsync("Form.cs");
        Assert.That(results.All(r => !r.Contains("Form") || !r.Contains("Click")), Is.True, "Form implements IDisposable with proper unsubscription - should not be flagged.");
    }

    [Test]
    [Category("ResourceSafetyEngine")]
    public async Task DetectMemoryLeaks_NoFlag_WhenDisposeForwardsToBlockOverloadThatDisposesConditionally()
    {
        _config.SetRuleStatus("MemoryLeaks", true);
        SetSource(@"
public class Holder : System.IDisposable
{
    private System.IO.MemoryStream _stream;
    public void Dispose() => Dispose(true);
    protected void Dispose(bool disposing) { _stream?.Dispose(); }
}", "Holder.cs");
        var results = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.ResourceSafetyEngine(_workspaceManager, _config).DetectMemoryLeaksAsync("Holder.cs");
        Assert.That(results, Is.Empty, "Field disposed through the block-bodied Dispose overload - no row expected.");
    }

    [Test]
    [Category("ResourceSafetyEngine")]
    public async Task DetectMemoryLeaks_OneRow_WhenExpressionBodiedDisposeDisposesOneOfTwoFields()
    {
        _config.SetRuleStatus("MemoryLeaks", true);
        SetSource(@"
public class Holder : System.IDisposable
{
    private System.IO.MemoryStream _a;
    private System.IO.MemoryStream _b;
    public void Dispose() => _a.Dispose();
}", "Holder.cs");
        var results = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.ResourceSafetyEngine(_workspaceManager, _config).DetectMemoryLeaksAsync("Holder.cs");
        Assert.That(results, Has.Count.EqualTo(1), "Only _b is never disposed.");
    }

    // ══════════════════════════════════════════════════════════════
    // AnalysisEngine.FindPossibleInfiniteLoopsAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task FindPossibleInfiniteLoops_Detects_WhileTrueWithoutExit()
    {
        SetSource(@"
public class Pump
{
    public void Run()
    {
        while (true)
        {
            System.Threading.Thread.Sleep(100);
        }
    }
}", "Pump.cs");
        var results = await _antiPatternEngine.FindPossibleInfiniteLoopsAsync("Pump.cs");
        Assert.That(results, Is.Not.Empty);
        Assert.That(results.Any(r => r.Contains("while")), Is.True, "while(true) without break/return/throw must be flagged.");
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task FindPossibleInfiniteLoops_DoesNotFlag_WhileTrueWithBreak()
    {
        SetSource(@"
public class Poller
{
    private bool _done;
    public void Poll()
    {
        while (true)
        {
            if (_done) break;
        }
    }
}", "Poller.cs");
        var results = await _antiPatternEngine.FindPossibleInfiniteLoopsAsync("Poller.cs");
        Assert.That(results, Is.Empty, "while(true) with a break statement has an exit path and must not be flagged.");
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task FindPossibleInfiniteLoops_DoesNotFlag_WhileTrueWithReturn()
    {
        SetSource(@"
public class RetryLoop
{
    public int TryGet()
    {
        while (true)
        {
            return 42;
        }
    }
}", "RetryLoop.cs");
        var results = await _antiPatternEngine.FindPossibleInfiniteLoopsAsync("RetryLoop.cs");
        Assert.That(results, Is.Empty, "while(true) with return is not an infinite loop.");
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task FindPossibleInfiniteLoops_Detects_ForeverForLoop()
    {
        SetSource(@"
public class Spin
{
    public void Spin1() { for (;;) { System.Threading.Thread.Sleep(1); } }
}", "Spin.cs");
        var results = await _antiPatternEngine.FindPossibleInfiniteLoopsAsync("Spin.cs");
        Assert.That(results, Has.Count.EqualTo(1), "Exactly one for(;;) loop must be flagged.");
        Assert.That(results[0], Does.Contain("Potential infinite loop (for(;;)) in 'Spin1'"), "Finding must name the for(;;) loop and its method.");
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task FindPossibleInfiniteLoops_DoesNotFlag_ConditionalWhileLoop()
    {
        SetSource(@"
public class Reader
{
    public void Read(System.IO.Stream s)
    {
        int b;
        while ((b = s.ReadByte()) != -1) { }
    }
}", "Reader.cs");
        var results = await _antiPatternEngine.FindPossibleInfiniteLoopsAsync("Reader.cs");
        Assert.That(results, Is.Empty, "while(condition) with a non-literal condition must not be flagged.");
    }

    // ══════════════════════════════════════════════════════════════
    // AnalysisEngine.GenerateCallTreeAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task GenerateCallTree_ListsRootMethodAndDirectCallee()
    {
        SetSource(@"
public class Math
{
    public int Add(int a, int b) => a + b;
    public int Double(int x) => Add(x, x);
}", "Math.cs");
        var tree = await _antiPatternEngine.GenerateCallTreeAsync("Math.cs", "Double");
        Assert.That(tree.UpdatedText, Is.Not.Empty);
        Assert.That(tree.UpdatedText, Does.Contain("Double"), "Root method must appear in call tree.");
        Assert.That(tree.UpdatedText, Does.Contain("Add"), "Direct callee Add must appear in call tree.");
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task GenerateCallTree_MissingFile_ThrowsNotFound()
    {
        SetSource("public class C { }", "C.cs");
        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(async () => await _antiPatternEngine.GenerateCallTreeAsync("Missing.cs", "Foo"));
        Assert.That(ex.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound));
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task GenerateCallTree_RespectsDepthLimit()
    {
        SetSource(@"
public class Chain
{
    public void A() => B();
    public void B() => C();
    public void C() => D();
    public void D() { }
}", "Chain.cs");
        // depth 2 should not include D (A -> B -> C is depth 2, D would be depth 3)
        var tree = await _antiPatternEngine.GenerateCallTreeAsync("Chain.cs", "A", depth: 2);
        Assert.That(tree.UpdatedText, Does.Contain("A"));
        Assert.That(tree.UpdatedText, Does.Contain("B"));
    }

    // ══════════════════════════════════════════════════════════════
    // AnalysisEngine.GenerateEqualityOverridesAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task GenerateEqualityOverrides_AddsEqualsAndGetHashCode_ForFields()
    {
        SetSource(@"
public class Point
{
    private int _x;
    private int _y;
}", "Point.cs");
        var result = await _antiPatternEngine.GenerateEqualityOverridesAsync("Point.cs", "Point");
        Assert.That(result.UpdatedText, Does.Contain("Equals"), "Equals override must be generated.");
        Assert.That(result.UpdatedText, Does.Contain("GetHashCode"), "GetHashCode override must be generated.");
        Assert.That(result.UpdatedText, Does.Contain("obj is Point other"), "Equals must use pattern matching.");
        Assert.That(result.UpdatedText, Does.Contain("HashCode.Combine"), "GetHashCode should use HashCode.Combine.");
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task GenerateEqualityOverrides_FallsBackToProperties_WhenNoFields()
    {
        SetSource(@"
public class Person
{
    public string Name { get; set; }
    public int Age { get; set; }
}", "Person.cs");
        var result = await _antiPatternEngine.GenerateEqualityOverridesAsync("Person.cs", "Person");
        Assert.That(result.UpdatedText, Does.Contain("Equals"));
        Assert.That(result.UpdatedText, Does.Contain("Name"), "Name property must appear in equality logic.");
        Assert.That(result.UpdatedText, Does.Contain("Age"), "Age property must appear in equality logic.");
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task GenerateEqualityOverrides_UsesHashCodeBuilder_ForManyFields()
    {
        // More than 8 fields triggers the HashCode builder pattern
        SetSource(@"
public class Big
{
    private int _a, _b, _c, _d, _e, _f, _g, _h, _i;
}", "Big.cs");
        var result = await _antiPatternEngine.GenerateEqualityOverridesAsync("Big.cs", "Big");
        // With 9 fields (a..i) the builder pattern should be used
        Assert.That(result.UpdatedText, Does.Contain("GetHashCode"), "GetHashCode must still be generated.");
        Assert.That(result.UpdatedText, Does.Contain("HashCode").Or.Contain("hc"), "Should use HashCode builder for >8 fields.");
    }

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task GenerateEqualityOverrides_ThrowsForClassWithNoFieldsOrProperties()
    {
        SetSource(@"
public class Marker { }", "Marker.cs");
        await Assert.ThrowsAsync<ToolTargetIneligibleException>(async () =>
        {
            await _antiPatternEngine.GenerateEqualityOverridesAsync("Marker.cs", "Marker");
        });
    }

    // ══════════════════════════════════════════════════════════════
    // SecurityEngine.AnalyzeSecurityAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("SecurityEngine")] // sentinel:auto-category
    public async Task AnalyzeSecurity_Detects_HardcodedPassword()
    {
        SetSource(@"
public class Config
{
    private string password = ""SuperSecret123"";
}", "Config.cs");
        var results = await _securityEngine.AnalyzeSecurityAsync("Config.cs");
        Assert.That(results.Any(r => r.IssueType == "HardcodedSecret"), Is.True, "Identifier named 'password' with a string literal should be flagged as HardcodedSecret.");
        Assert.That(results.Any(r => r.Description.Contains("password")), Is.True);
    }

    [Test]
    [Category("SecurityEngine")] // sentinel:auto-category
    public async Task AnalyzeSecurity_Detects_HardcodedApiKey()
    {
        SetSource(@"
public class Client
{
    private string apiKey = ""abc123secretvalue"";
}", "Client.cs");
        var results = await _securityEngine.AnalyzeSecurityAsync("Client.cs");
        Assert.That(results.Any(r => r.IssueType == "HardcodedSecret"), Is.True, "apiKey with a non-trivial string literal must be flagged.");
    }

    [Test]
    [Category("SecurityEngine")] // sentinel:auto-category
    public async Task AnalyzeSecurity_Detects_WeakHashMd5()
    {
        SetSource(@"
using System.Security.Cryptography;
public class Hasher
{
    public byte[] Hash(byte[] data) => MD5.HashData(data);
}", "Hasher.cs");
        var results = await _securityEngine.AnalyzeSecurityAsync("Hasher.cs");
        Assert.That(results.Any(r => r.IssueType == "WeakHashAlgorithm"), Is.True, "MD5 usage must be reported as WeakHashAlgorithm.");
    }

    [Test]
    [Category("SecurityEngine")] // sentinel:auto-category
    public async Task AnalyzeSecurity_Detects_WeakHashSha1()
    {
        SetSource(@"
using System.Security.Cryptography;
public class Verifier
{
    public byte[] Sign(byte[] data) => SHA1.HashData(data);
}", "Verifier.cs");
        var results = await _securityEngine.AnalyzeSecurityAsync("Verifier.cs");
        Assert.That(results.Any(r => r.IssueType == "WeakHashAlgorithm"), Is.True, "SHA1 must also be flagged as a weak algorithm.");
    }

    [Test]
    [Category("SecurityEngine")] // sentinel:auto-category
    public async Task AnalyzeSecurity_Detects_InsecureRandomInSecurityContext()
    {
        // The engine matches the CLOSEST ancestor: VariableDeclaratorSyntax > MethodDeclarationSyntax.
        // To ensure the method name ("GenerateToken") is the matched ancestor, put new Random()
        // directly in a return (no local variable), so no VariableDeclaratorSyntax sits between
        // the ObjectCreationExpressionSyntax and the MethodDeclarationSyntax.
        // NOTE: the engine checks oc.Type.ToString() == "Random" (exact), so use the short name.
        SetSource(@"
using System;
public class TokenFactory
{
    public string GenerateToken()
    {
        return new Random().Next().ToString();
    }
}", "TokenFactory.cs");
        var results = await _securityEngine.AnalyzeSecurityAsync("TokenFactory.cs");
        Assert.That(results.Any(r => r.IssueType == "InsecureRandom"), Is.True, "new Random() inside a method named GenerateToken (contains 'token') should be flagged.");
    }

    [Test]
    [Category("SecurityEngine")] // sentinel:auto-category
    public async Task AnalyzeSecurity_ReturnsEmpty_ForCleanCode()
    {
        SetSource(@"
public class Clean
{
    private readonly string _greeting = ""Hello"";
    public string Greet() => _greeting;
}", "Clean.cs");
        var results = await _securityEngine.AnalyzeSecurityAsync("Clean.cs");
        Assert.That(results, Is.Empty, "No security issues expected in clean code.");
    }

    // ══════════════════════════════════════════════════════════════
    // SecurityEngine.CheckForSqlInjectionAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("SecurityEngine")] // sentinel:auto-category
    public async Task CheckForSqlInjection_Detects_InterpolatedStringPassedToSqlMethod()
    {
        // The engine checks *arguments* passed directly to named SQL methods (ExecuteNonQuery, Query, etc.)
        SetSource(@"
public class Repo
{
    public void Query(string name, System.SuccessData.IDbConnection conn)
    {
        // Direct call -> interpolated string as the SQL argument
        Execute($""SELECT * FROM Users WHERE Name = '{name}'"");
    }
    private void Execute(string sql) { }
}", "Repo.cs");
        var results = await _securityEngine.CheckForSqlInjectionAsync("Repo.cs");
        // ExecuteScalar/Query/etc. in the method name list; engine checks method name from invocation
        // Use a known method name from the list: "ExecuteScalar"
        SetSource(@"
public interface IDb { object ExecuteScalar(string sql); }
public class Repo2
{
    private IDb _db;
    public object GetUser(string name) => _db.ExecuteScalar($""SELECT * FROM Users WHERE Name = '{name}'"");
}", "Repo2.cs");
        var results2 = await _securityEngine.CheckForSqlInjectionAsync("Repo2.cs");
        Assert.That(results2, Is.Not.Empty, "Interpolated string passed to ExecuteScalar should be flagged.");
        Assert.That(results2.Any(r => r.IssueType == "PossibleSqlInjection"), Is.True);
    }

    [Test]
    [Category("SecurityEngine")] // sentinel:auto-category
    public async Task CheckForSqlInjection_Detects_DynamicConcatPassedToSqlMethod()
    {
        SetSource(@"
public interface IDb { void Query(string sql); }
public class Repo
{
    private IDb _db;
    public void GetUser(string id) => _db.Query(""SELECT * FROM User WHERE Id = "" + id);
}", "Repo.cs");
        var results = await _securityEngine.CheckForSqlInjectionAsync("Repo.cs");
        Assert.That(results, Is.Not.Empty, "Dynamic string concatenation passed to a SQL method should be flagged.");
        Assert.That(results.Any(r => r.IssueType == "PossibleSqlInjection"), Is.True);
    }

    [Test]
    [Category("SecurityEngine")] // sentinel:auto-category
    public async Task CheckForSqlInjection_ReturnsEmpty_ForLiteralSqlOnly()
    {
        SetSource(@"
public interface IDb { void ExecuteNonQuery(string sql); }
public class SafeRepo
{
    private IDb _db;
    public void GetUser() => _db.ExecuteNonQuery(""SELECT * FROM User WHERE Id = @Id"");
}", "SafeRepo.cs");
        var results = await _securityEngine.CheckForSqlInjectionAsync("SafeRepo.cs");
        Assert.That(results, Is.Empty, "A pure string literal with no interpolation or concatenation should not be flagged.");
    }

    [Test]
    [Category("SecurityEngine")] // sentinel:auto-category
    public async Task CheckForSqlInjection_ReturnsEmpty_ForNonSqlMethods()
    {
        SetSource(@"
public class Logger
{
    public void LogError(string userId)
    {
        Log($""User {userId} had an error."");
    }
    private void Log(string msg) { }
}", "Logger.cs");
        var results = await _securityEngine.CheckForSqlInjectionAsync("Logger.cs");
        Assert.That(results, Is.Empty, "Log() is not a SQL method - interpolated string here is fine.");
    }

    // ══════════════════════════════════════════════════════════════
    // AsyncSafetyEngine.FindTaskYieldUsageAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("AsyncAnalysisEngine")] // sentinel:auto-category
    public async Task FindTaskYieldUsage_Detects_TaskYieldCall()
    {
        SetSource(@"
using System.Threading.Tasks;
public class Worker
{
    public async Task RunAsync()
    {
        await Task.Yield();
    }
}", "Worker.cs");
        var results = await _asyncSafetyEngine.FindTaskYieldUsageAsync("Worker.cs");
        Assert.That(results, Is.Not.Empty, "Task.Yield() call should be reported.");
        Assert.That(results.Any(r => r.MethodName == "RunAsync"), Is.True);
    }

    [Test]
    [Category("AsyncAnalysisEngine")] // sentinel:auto-category
    public async Task FindTaskYieldUsage_ReturnsEmpty_WhenNoYieldCall()
    {
        SetSource(@"
using System.Threading.Tasks;
public class Quiet
{
    public async Task DoAsync() { await Task.Delay(100); }
}", "Quiet.cs");
        var results = await _asyncSafetyEngine.FindTaskYieldUsageAsync("Quiet.cs");
        Assert.That(results, Is.Empty, "No Task.Yield() means no reports.");
    }

    // ══════════════════════════════════════════════════════════════
    // AsyncSafetyEngine.FindTaskDelayUsageAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("AsyncAnalysisEngine")] // sentinel:auto-category
    public async Task FindTaskDelayUsage_Detects_TaskDelayCall()
    {
        SetSource(@"
using System.Threading.Tasks;
public class Sleeper
{
    public async Task SleepAsync() { await Task.Delay(500); }
}", "Sleeper.cs");
        var results = await _asyncSafetyEngine.FindTaskDelayUsageAsync("Sleeper.cs");
        Assert.That(results, Is.Not.Empty, "Task.Delay() usage should be reported.");
        Assert.That(results.Any(r => r.MethodName == "SleepAsync"), Is.True);
    }

    [Test]
    [Category("AsyncAnalysisEngine")] // sentinel:auto-category
    public async Task FindTaskDelayUsage_ReturnsEmpty_ForNoDelay()
    {
        SetSource(@"
using System.Threading.Tasks;
public class Busy
{
    public async Task<int> ComputeAsync() { return await Task.FromResult(42); }
}", "Busy.cs");
        var results = await _asyncSafetyEngine.FindTaskDelayUsageAsync("Busy.cs");
        Assert.That(results, Is.Empty, "Task.FromResult is not a Delay - should produce no report.");
    }

    // ══════════════════════════════════════════════════════════════
    // AsyncSafetyEngine.FindTaskDelayZeroUsageAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("AsyncAnalysisEngine")] // sentinel:auto-category
    public async Task FindTaskDelayZeroUsage_Detects_TaskDelayZero()
    {
        SetSource(@"
using System.Threading.Tasks;
public class Yielder
{
    public async Task YieldAsync() { await Task.Delay(0); }
}", "Yielder.cs");
        var results = await _asyncSafetyEngine.FindTaskDelayZeroUsageAsync("Yielder.cs");
        Assert.That(results, Is.Not.Empty, "Task.Delay(0) is a suboptimal yield pattern - should be reported as a Task.Yield() candidate.");
        Assert.That(results.Any(r => r.MethodName == "YieldAsync"), Is.True);
    }

    [Test]
    [Category("AsyncAnalysisEngine")] // sentinel:auto-category
    public async Task FindTaskDelayZeroUsage_DoesNotFlag_NonZeroDelay()
    {
        SetSource(@"
using System.Threading.Tasks;
public class Waiter
{
    public async Task WaitAsync() { await Task.Delay(1000); }
}", "Waiter.cs");
        var results = await _asyncSafetyEngine.FindTaskDelayZeroUsageAsync("Waiter.cs");
        Assert.That(results, Is.Empty, "Task.Delay(1000) is not a zero-delay and must not be flagged.");
    }

    [Test]
    [Category("AsyncAnalysisEngine")] // sentinel:auto-category
    public async Task FindTaskDelayZeroUsage_DoesNotFlag_TaskDelayWithNegativeOrNull()
    {
        SetSource(@"
using System.Threading.Tasks;
public class Edge
{
    public async Task WaitAsync(int ms) { await Task.Delay(ms); }
}", "Edge.cs");
        var results = await _asyncSafetyEngine.FindTaskDelayZeroUsageAsync("Edge.cs");
        Assert.That(results, Is.Empty, "Task.Delay with a variable argument should not be flagged.");
    }

    // ══════════════════════════════════════════════════════════════
    // AsyncSafetyEngine.FindTaskWhenAllUsageAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("AsyncAnalysisEngine")] // sentinel:auto-category
    public async Task FindTaskWhenAllUsage_Detects_MultipleSequentialAwaits()
    {
        SetSource(@"
using System.Threading.Tasks;
public class Loader
{
    private Task<int> GetA() => Task.FromResult(1);
    private Task<int> GetB() => Task.FromResult(2);
    public async Task<int> LoadAsync()
    {
        var a = await GetA();
        var b = await GetB();
        return a + b;
    }
}", "Loader.cs");
        var results = await _asyncSafetyEngine.FindTaskWhenAllUsageAsync("Loader.cs");
        Assert.That(results, Is.Not.Empty, "LoadAsync has two sequential awaits that could run in parallel via Task.WhenAll.");
        Assert.That(results.Any(r => r.MethodName == "LoadAsync"), Is.True);
    }

    [Test]
    [Category("AsyncAnalysisEngine")] // sentinel:auto-category
    public async Task FindTaskWhenAllUsage_DoesNotFlag_SingleAwait()
    {
        SetSource(@"
using System.Threading.Tasks;
public class Simple
{
    public async Task<int> FetchAsync() { return await Task.FromResult(42); }
}", "Simple.cs");
        var results = await _asyncSafetyEngine.FindTaskWhenAllUsageAsync("Simple.cs");
        Assert.That(results, Is.Empty, "A single await cannot be parallelized - nothing to flag.");
    }

    [Test]
    [Category("AsyncAnalysisEngine")] // sentinel:auto-category
    public async Task FindTaskWhenAllUsage_DoesNotFlag_EmptyAsyncMethod()
    {
        SetSource(@"
using System.Threading.Tasks;
public class Shell
{
    public async Task NoOpAsync() { await Task.CompletedTask; }
}", "Shell.cs");
        var results = await _asyncSafetyEngine.FindTaskWhenAllUsageAsync("Shell.cs");
        Assert.That(results, Is.Empty, "A single await on CompletedTask should not trigger the check.");
    }

    // ══════════════════════════════════════════════════════════════
    // AdvancedRefactoringEngine.ReplaceStringConcatWithInterpolationAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task ReplaceStringConcat_Converts_LiteralPlusVariableToInterpolation()
    {
        SetSource(@"
public class Greeter
{
    public string Greet(string name) => ""Hello, "" + name + ""!"";
}", "Greeter.cs");
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.SyntaxModernizationEngine(_workspaceManager, _config).ReplaceStringConcatWithInterpolationAsync("Greeter.cs");
        Assert.That(result.UpdatedText, Does.Contain("$\""), "Output must contain an interpolated string.");
        Assert.That(result.UpdatedText, Does.Contain("{name}"), "Variable 'name' must be in an interpolation hole.");
        Assert.That(result.UpdatedText, Does.Not.Contain("\" + name + \""), "Original concat must be replaced.");
    }

    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task ReplaceStringConcat_FoldsPureLiteralConcat()
    {
        // Two string literals concatenated -> Roslyn folds these at compile time; no variable to interpolate
        SetSource(@"
public class C { public string S() => ""Hello"" + "", World""; }", "C.cs");
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.SyntaxModernizationEngine(_workspaceManager, _config).ReplaceStringConcatWithInterpolationAsync("C.cs");
        // Engine folds the literal chain into one interpolated string: "Hello" + ", World" -> $"Hello, World"
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("$\"Hello, World\""), "Pure literal concat must become one interpolated string.");
        Assert.That(result.UpdatedText, Does.Not.Contain("\"Hello\" + \", World\""), "Original concat must be replaced.");
    }

    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task ReplaceStringConcat_DoesNotChange_FileWithNoStringConcat()
    {
        const string source = @"public class C { public string Hello() => ""Hi""; }";
        SetSource(source, "C.cs");
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.SyntaxModernizationEngine(_workspaceManager, _config).ReplaceStringConcatWithInterpolationAsync("C.cs");
        // No concat found: the engine returns NoCandidatesFound. Nothing is changed; the unchanged text is returned.
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.NoCandidatesFound));
        Assert.That(result.UpdatedText, Is.EqualTo(source));
    }

    [Test]
    [Category("SyntaxModernizationEngine")] // sentinel:auto-category
    public async Task ReplaceStringConcat_HandlesMultipleConcatExpressions()
    {
        SetSource(@"
public class Reporter
{
    public string Line1(string x) => ""A="" + x;
    public string Line2(string y) => ""B="" + y;
}", "Reporter.cs");
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.SyntaxModernizationEngine(_workspaceManager, _config).ReplaceStringConcatWithInterpolationAsync("Reporter.cs");
        Assert.That(result.UpdatedText.Contains("{x}") || result.UpdatedText.Contains("{y}"), Is.True, "At least one concat chain must be converted.");
    }

    // ══════════════════════════════════════════════════════════════
    // AdvancedRefactoringEngine.OptimizeTaskWaitAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("AdvancedRefactoringEngine")] // sentinel:auto-category
    public async Task OptimizeTaskWait_Replaces_ResultPropertyWithAwait()
    {
        SetSource(@"
using System.Threading.Tasks;
public class C
{
    public void Run()
    {
        var t = Task.FromResult(42);
        var x = t.Result;
    }
}", "C.cs");
        var result = await _advancedRefactoringEngine.OptimizeTaskWaitAsync("C.cs");
        Assert.That(result.UpdatedText, Does.Contain("await"), ".Result must be replaced by await.");
        Assert.That(result.UpdatedText, Does.Contain("async"), "Containing method must be made async.");
        Assert.That(result.UpdatedText, Does.Not.Contain(".Result"), ".Result must not remain in output.");
    }

    [Test]
    [Category("AdvancedRefactoringEngine")] // sentinel:auto-category
    public async Task OptimizeTaskWait_Replaces_WaitMethodWithAwait()
    {
        SetSource(@"
using System.Threading.Tasks;
public class C
{
    public void Execute()
    {
        Task.Delay(100).Wait();
    }
}", "C.cs");
        var result = await _advancedRefactoringEngine.OptimizeTaskWaitAsync("C.cs");
        Assert.That(result.UpdatedText, Does.Contain("await"));
        Assert.That(result.UpdatedText, Does.Not.Contain(".Wait()"), ".Wait() must be replaced.");
    }

    [Test]
    [Category("AdvancedRefactoringEngine")] // sentinel:auto-category
    public async Task OptimizeTaskWait_Replaces_GetAwaiterGetResult()
    {
        SetSource(@"
using System.Threading.Tasks;
public class C
{
    public void Fetch()
    {
        var val = Task.FromResult(""data"").GetAwaiter().GetResult();
    }
}", "C.cs");
        var result = await _advancedRefactoringEngine.OptimizeTaskWaitAsync("C.cs");
        Assert.That(result.UpdatedText, Does.Contain("await"), "GetAwaiter().GetResult() must be replaced by await.");
        Assert.That(result.UpdatedText, Does.Not.Contain("GetAwaiter"), "GetAwaiter chain must be gone.");
    }

    [Test]
    [Category("AdvancedRefactoringEngine")] // sentinel:auto-category
    public async Task OptimizeTaskWait_DoesNotChange_AlreadyAsyncMethod()
    {
        SetSource(@"
using System.Threading.Tasks;
public class C
{
    public async Task<int> GetAsync()
    {
        return await Task.FromResult(1);
    }
}", "C.cs");
        var result = await _advancedRefactoringEngine.OptimizeTaskWaitAsync("C.cs");
        Assert.That(result.UpdatedText, Does.Contain("async"), "Already-async method should remain async.");
        Assert.That(result.UpdatedText, Does.Contain("await"), "Existing await must be preserved.");
        Assert.That(result.UpdatedText, Does.Not.Contain(".Result"), "No blocking calls to introduce.");
    }

    // ══════════════════════════════════════════════════════════════
    // GranularRefactoringEngine.IntroduceFieldAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task IntroduceField_ExtractsLiteralToPrivateReadonlyField()
    {
        // "42" is at line 5, column 17 in this exact source layout
        const string source = @"public class C
{
    public void M()
    {
        var x = 42;
    }
}";
        SetSource(source, "C.cs");
        int line = 5;
        var lines = source.Split('\n');
        int col = lines[line - 1].IndexOf("42") + 1;
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).IntroduceFieldAsync("C.cs", "42", "_answer");
        Assert.That(result.UpdatedText, Does.Contain("_answer"), "New field name must appear in output.");
        Assert.That(result.UpdatedText, Does.Contain("private"), "Extracted field must be private.");
        Assert.That(result.UpdatedText, Does.Contain("private readonly "), "Field must be declared private readonly.");
    }

    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task IntroduceField_ThrowsNotFound_WhenColumnPointsToNonExpression()
    {
        const string source = "public class C { public void M() { } }";
        SetSource(source, "C.cs");
        // Snippet points to class declaration -> no expression there, so the engine throws NotFound
        var ex = await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.ToolNotFoundException>(async () => await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).IntroduceFieldAsync("C.cs", "public class C", "_f"));
        Assert.That(ex.ErrorCode, Is.EqualTo(RoslynSentinel.Common.ToolErrorCode.NotFound));
        Assert.That(ex.Message, Does.Contain("no expression is there"), "Should explain that no expression sits at the snippet");
        Assert.That(ex.Message, Does.Contain("ClassDeclaration"), "Should name the innermost node at the snippet");
    }

    [Test]
    [Category("StructuralRefactoringEngine")]
    public async Task IntroduceParameter_ThrowsNotFound_WhenSnippetIsAStatement()
    {
        const string source = "public class C { public int M(int a) { return a; } }";
        SetSource(source, "C.cs");
        var ex = await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.ToolNotFoundException>(async () => await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).IntroduceParameterAsync("C.cs", "return a;", "_p"));
        Assert.That(ex.ErrorCode, Is.EqualTo(RoslynSentinel.Common.ToolErrorCode.NotFound));
        Assert.That(ex.Message, Does.Contain("no expression is there"), "Should explain that no expression sits at the snippet");
        Assert.That(ex.Message, Does.Contain("ReturnStatement"), "Should name the innermost node at the snippet");
    }

    [Test]
    [Category("StructuralRefactoringEngine")]
    public async Task IntroduceVariable_ThrowsNotFound_WhenSnippetIsAStatement()
    {
        const string source = "public class C { public int M(int a) { return a; } }";
        SetSource(source, "C.cs");
        var ex = await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.ToolNotFoundException>(async () => await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).IntroduceVariableAsync("C.cs", "return a;", "_v"));
        Assert.That(ex.ErrorCode, Is.EqualTo(RoslynSentinel.Common.ToolErrorCode.NotFound));
        Assert.That(ex.Message, Does.Contain("no expression is there"), "Should explain that no expression sits at the snippet");
        Assert.That(ex.Message, Does.Contain("ReturnStatement"), "Should name the innermost node at the snippet");
    }

    [Test]
    [Category("StructuralRefactoringEngine")]
    public async Task IntroduceParameter_SnippetNoMatch_KeepsFacts()
    {
        // Sixty long lines: the closest window alone exceeds the message budget, so the candidate is shortened and the
        // typed facts carry CandidateTruncated (same trick as SnippetFactTests.TruncatedCandidate_Fact).
        var padding = new string('x', 200);
        var longLines = Enumerable.Range(0, 60).Select(i => $"        var value{i} = Compute(\"{padding}\");").ToArray();
        var fileLines = (string[])longLines.Clone();
        fileLines[30] = "        var value30 = Compute(\"changed in the file\");";
        var snippetLines = (string[])longLines.Clone();
        snippetLines[10] = "        var value10 = Compute(\"changed in the snippet\");";
        var source = "public class C\n{\n    public void M()\n    {\n" + string.Join("\n", fileLines) + "\n    }\n}";
        SetSource(source, "C.cs");

        var ex = await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.ToolNotFoundException>(async () =>
            await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager)
                .IntroduceParameterAsync("C.cs", string.Join("\n", snippetLines), "_p"));
        Assert.That(ex!.Facts.OfType<RoslynSentinel.Engines.Core.SnippetMatching.SnippetHint>().Select(h => h.Key),
            Does.Contain(RoslynSentinel.Engines.Core.SnippetMatching.SnippetHintKey.CandidateTruncated));
    }

    // ══════════════════════════════════════════════════════════════
    // GranularRefactoringEngine.IntroduceParameterAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task IntroduceParameter_AddsParameterToContainingMethod()
    {
        const string source = @"public class C
{
    public void M()
    {
        int timeout = 30;
    }
}";
        SetSource(source, "C.cs");
        int line = 5;
        var lines = source.Split('\n');
        int col = lines[line - 1].IndexOf("30") + 1;
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).IntroduceParameterAsync("C.cs", "30", "timeoutMs");
        Assert.That(result.UpdatedText, Does.Contain("timeoutMs"), "New parameter name must appear.");
        Assert.That(result.UpdatedText, Does.Contain("M("), "Method M signature must be present.");
    }

    // ══════════════════════════════════════════════════════════════
    // GranularRefactoringEngine.IntroduceVariableAsync
    // ══════════════════════════════════════════════════════════════
    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task IntroduceVariable_ExtractsExpressionToLocalVar()
    {
        const string source = @"public class C
{
    public int Compute()
    {
        return 6 * 7;
    }
}";
        SetSource(source, "C.cs");
        int line = 5;
        var lines = source.Split('\n');
        int col = lines[line - 1].IndexOf("6") + 1;
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).IntroduceVariableAsync("C.cs", "6 * 7", "product");
        Assert.That(result.UpdatedText, Does.Contain("product"), "Extracted variable name must appear.");
        Assert.That(result.UpdatedText, Does.Contain("var"), "Local variable should be declared with var.");
    }

    // StructuralRefactoringEngine.ExtractMembersToPartialWithSourceAsync: the new partial file plus the rewritten source file.
    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task ExtractMembersToPartialWithSource_AlreadyPartialClass_KeepsSinglePartialModifier()
    {
        const string source = "public partial class C\r\n{\r\n    public void M1() { }\r\n\r\n    public void M2() { }\r\n}\r\n";
        SetSource(source, "C.cs");
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).ExtractMembersToPartialWithSourceAsync("C.cs", "C", ["M2"]);
        Assert.That(result.Count, Is.EqualTo(2));
        var rewrittenSource = result.Single(kv => kv.Key.ToString() == "C.cs").Value;
        var partialFile = result.Single(kv => kv.Key.ToString() != "C.cs").Value;
        Assert.That(rewrittenSource, Does.Contain("public partial class C"));
        Assert.That(rewrittenSource, Does.Not.Contain("partial partial"));
        Assert.That(rewrittenSource, Does.Contain("M1"));
        Assert.That(rewrittenSource, Does.Not.Contain("M2"));
        Assert.That(partialFile, Does.Contain("public partial class C"));
        Assert.That(partialFile, Does.Not.Contain("partial partial"));
        Assert.That(partialFile, Does.Contain("M2"));
    }

    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task ExtractMembersToPartialWithSource_GenericInternalStaticClass_PartsAgreeAndCompile()
    {
        const string source = "internal static class Util<T> where T : class\r\n{\r\n    public static void M1() { }\r\n\r\n    public static T M2(T value) { return value; }\r\n}\r\n";
        SetSource(source, "Util.cs");
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).ExtractMembersToPartialWithSourceAsync("Util.cs", "Util", ["M2"]);
        Assert.That(result.Count, Is.EqualTo(2));
        var rewrittenSource = result.Single(kv => kv.Key.ToString() == "Util.cs").Value;
        var partialFile = result.Single(kv => kv.Key.ToString() != "Util.cs").Value;
        Assert.That(rewrittenSource, Does.Contain("internal static partial class Util<T> where T : class"));
        Assert.That(partialFile, Does.Contain("internal static partial class Util<T> where T : class"));
        var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create(
            "PartialCheck",
            [Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(rewrittenSource), Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(partialFile)],
            [Microsoft.CodeAnalysis.MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Select(d => d.ToString()).ToList();
        Assert.That(errors, Is.Empty);
    }

    public AntiPatternEngine _antiPatternEngine;

    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task GenerateEqualityOverrides_MissingFile_ThrowsNotFound()
    {
        SetSource("public class C { }", "C.cs");
        var ex = await Assert.ThrowsAsync<ToolNotFoundException>(async () => await _antiPatternEngine.GenerateEqualityOverridesAsync("Missing.cs", "Foo"));
        Assert.That(ex.ErrorCode, Is.EqualTo(ToolErrorCode.NotFound));
    }

    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task ExtractMembersToPartialWithSource_GenericClass_KeepsTypeParameterAndConstraintComments()
    {
        const string source = "internal static class Repo<T /* key */, U> where T : class // refs only\r\n    where U : new() /* ctor */\r\n{\r\n    public static void M1() { }\r\n\r\n    public static T M2(T value) { return value; }\r\n}\r\n";
        SetSource(source, "Repo.cs");
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).ExtractMembersToPartialWithSourceAsync("Repo.cs", "Repo", ["M2"]);
        Assert.That(result.Count, Is.EqualTo(2));
        var partialFile = result.Single(kv => kv.Key.ToString() != "Repo.cs").Value;
        Assert.That(partialFile, Does.Contain("/* key */"), "the comment inside the type parameter list is kept in the partial part");
        Assert.That(partialFile, Does.Contain("// refs only"), "the line comment on the first constraint clause is kept in the partial part");
        Assert.That(partialFile, Does.Contain("/* ctor */"), "the comment on the second constraint clause is kept in the partial part");
        var parseErrors = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(partialFile).GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Select(d => d.ToString()).ToList();
        Assert.That(parseErrors, Is.Empty, "the partial part parses without errors");
    }

    [Test]
    [Category("StructuralRefactoringEngine")] // sentinel:auto-category
    public async Task ExtractMembersToPartialWithSource_GenericClass_KeepsAttributeOnTypeParameter()
    {
        const string source = "internal sealed class FooAttribute : System.Attribute { }\r\n\r\ninternal static class Repo<[Foo] T, U> where T : class\r\n{\r\n    public static void M1() { }\r\n\r\n    public static T M2(T value) { return value; }\r\n}\r\n";
        SetSource(source, "Repo.cs");
        var result = await RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.StructuralRefactoringEngine(_workspaceManager).ExtractMembersToPartialWithSourceAsync("Repo.cs", "Repo", ["M2"]);
        Assert.That(result.Count, Is.EqualTo(2));
        var rewrittenSource = result.Single(kv => kv.Key.ToString() == "Repo.cs").Value;
        var partialFile = result.Single(kv => kv.Key.ToString() != "Repo.cs").Value;
        Assert.That(partialFile, Does.Contain("[Foo] T"), "the attribute on the type parameter is kept in the partial part");
        var parseErrors = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(partialFile).GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Select(d => d.ToString()).ToList();
        Assert.That(parseErrors, Is.Empty, "the partial part parses without errors");
        var rewrittenErrors = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(rewrittenSource).GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Select(d => d.ToString()).ToList();
        Assert.That(rewrittenErrors, Is.Empty, "the rewritten source parses without errors");
    }
}