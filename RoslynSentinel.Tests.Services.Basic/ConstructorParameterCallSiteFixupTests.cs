using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.SignatureEdit;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Basic;

#pragma warning disable CS8618

using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// ConstructorParameterTool(add, callSiteFixups): the new argument is added at every call site of the
/// constructor in one atomic change set. Engine-level tests exercise
/// MemberRefactoringEngine.AddConstructorParameterWithCallSitesAsync; the ConstructorParameterTool_*
/// tests go through the tool surface (error codes, dryRun, compile gate).
/// </summary>
[TestFixture]
[Category("AddConstructorParameterCascadeResult")] // sentinel:auto-category
public class ConstructorParameterCallSiteFixupTests
{
    private IWorkspaceManager _workspaceManager;
    private SignatureEditEngine _signatureEditEngine;
    private BasicRefactoringEngine _basicRefactoringEngine;
    private SymbolNavigationEngine _symbolNavigationEngine;

    private const string SvcSource = """
namespace TestProj;
public class Config { }
public class Svc
{
    public Svc(int a) { }
}
""";

    private const string SimpleCaller = """
namespace TestProj;
public class Caller
{
    public Svc Make()
    {
        return new Svc(1);
    }
}
""";

    private const string OtherCaller = "namespace TestProj;\npublic class Other { public Svc Make() => new Svc(3); }";

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _symbolNavigationEngine = Support.Basic.TestTools.Create<SymbolNavigationEngine>(_workspaceManager);
        _basicRefactoringEngine = Support.Basic.TestTools.Create<BasicRefactoringEngine>(_workspaceManager);
        _signatureEditEngine = global::RoslynSentinel.Tests.Support.Basic.TestEngines.SignatureEditEngine(_workspaceManager);
    }

    [TearDown]
    public void TearDown() => _workspaceManager.Dispose();

    private void SetFiles(params (string name, string content)[] files) =>
        _workspaceManager.SetTestSolution(TestSolutionBuilder.CreateSolutionWithProject("TestProj", files));

    private static int LineOf(string source, string needle) =>
        source.Split('\n').Select((text, index) => (text, index)).First(t => t.text.Contains(needle)).index + 1;

    private Task<AddConstructorParameterCascadeResult> CascadeAsync(string className, Dictionary<string, string> fixups, string file = "Svc.cs", string? defaultValue = null) =>
        _signatureEditEngine.AddConstructorParameterWithCallSitesAsync(file, className, "config", "Config", fixups, defaultValue: defaultValue);

    private static string ChangeFor(AddConstructorParameterCascadeResult result, string fileName) =>
        result.Changes.Single(kv => Path.GetFileName(kv.Key.ToString()) == fileName).Value;

    private RefactoringSignatureService CreateSignatureTools() =>
        new RefactoringSignatureService(
            _basicRefactoringEngine,
            Support.Basic.TestEngines.SignatureEditEngine(_workspaceManager),
            _workspaceManager,
            Support.Basic.TestEngines.ValidationEngine(_workspaceManager),
            _symbolNavigationEngine,
            NullLogger<RefactoringSignatureService>.Instance,
            new ValidateAndApplyService(null));

    [Test]
    public async Task AddConstructorParameter_CallSiteFixups_ExactKey_AddsArgumentAtThatSite()
    {
        SetFiles(("Svc.cs", SvcSource), ("Caller.cs", SimpleCaller));

        var result = await CascadeAsync("Svc", new() { [$"Caller.cs:{LineOf(SimpleCaller, "new Svc(1)")}"] = "cfg" });

        Assert.That(result.CallSitesUpdated, Is.EqualTo(1));
        Assert.That(ChangeFor(result, "Caller.cs"), Does.Contain("new Svc(1, cfg)"));
        Assert.That(ChangeFor(result, "Svc.cs"), Does.Contain("Config config").And.Contain("_config = config"));
        Assert.That(result.Changes, Has.Count.EqualTo(2), "Class file plus the one caller file.");
    }

    [Test]
    public async Task AddConstructorParameter_CallSiteFixups_FileWildcard_AddsArgumentAtEverySiteInFile()
    {
        var caller = """
namespace TestProj;
public class Caller
{
    public void Make()
    {
        var a = new Svc(1);
        var b = new Svc(2);
    }
}
""";
        SetFiles(("Svc.cs", SvcSource), ("Caller.cs", caller));

        var result = await CascadeAsync("Svc", new() { ["Caller.cs:*"] = "cfg" });

        Assert.That(result.CallSitesUpdated, Is.EqualTo(2));
        Assert.That(ChangeFor(result, "Caller.cs"), Does.Contain("new Svc(1, cfg)").And.Contain("new Svc(2, cfg)"));
    }

    [Test]
    public async Task AddConstructorParameter_CallSiteFixups_GlobalWildcard_AddsArgumentAcrossFiles()
    {
        SetFiles(("Svc.cs", SvcSource),
            ("A.cs", "namespace TestProj;\npublic class A { public Svc Make() => new Svc(1); }"),
            ("B.cs", "namespace TestProj;\npublic class B { public Svc Make() => new Svc(2); }"));

        var result = await CascadeAsync("Svc", new() { ["*"] = "cfg" });

        Assert.That(result.CallSitesUpdated, Is.EqualTo(2));
        Assert.That(ChangeFor(result, "A.cs"), Does.Contain("new Svc(1, cfg)"));
        Assert.That(ChangeFor(result, "B.cs"), Does.Contain("new Svc(2, cfg)"));
    }

    [Test]
    public async Task AddConstructorParameter_CallSiteFixups_Precedence_ExactBeatsFileBeatsGlobal()
    {
        var caller = """
namespace TestProj;
public class Caller
{
    public void Make()
    {
        var a = new Svc(1);
        var b = new Svc(2);
    }
}
""";
        SetFiles(("Svc.cs", SvcSource), ("Caller.cs", caller), ("Other.cs", OtherCaller));

        var result = await CascadeAsync("Svc", new()
        {
            [$"Caller.cs:{LineOf(caller, "new Svc(1)")}"] = "exactCfg",
            ["Caller.cs:*"] = "fileCfg",
            ["*"] = "globalCfg",
        });

        Assert.That(ChangeFor(result, "Caller.cs"), Does.Contain("new Svc(1, exactCfg)").And.Contain("new Svc(2, fileCfg)"));
        Assert.That(ChangeFor(result, "Other.cs"), Does.Contain("new Svc(3, globalCfg)"));
    }

    [Test]
    public async Task AddConstructorParameter_CallSiteFixups_TrailingOptionalsOmitted_UsesNamedArgument()
    {
        var svc = """
namespace TestProj;
public class Config { }
public class Svc
{
    public Svc(int a, int b = 5) { }
}
""";
        var caller = """
namespace TestProj;
public class Caller
{
    public void Make()
    {
        var omitted = new Svc(1);
        var full = new Svc(1, 2);
        var named = new Svc(a: 1, b: 2);
    }
}
""";
        SetFiles(("Svc.cs", svc), ("Caller.cs", caller));

        // defaultValue keeps the new parameter legal after the existing optional one.
        var result = await CascadeAsync("Svc", new() { ["*"] = "cfg" }, defaultValue: "null");

        var text = ChangeFor(result, "Caller.cs");
        Assert.That(text, Does.Contain("new Svc(1, config: cfg)"), "Omitted trailing optional: a positional argument would bind to 'b'.");
        Assert.That(text, Does.Contain("new Svc(1, 2, cfg)"), "All parameters supplied: positional is correct.");
        Assert.That(text, Does.Contain("new Svc(a: 1, b: 2, config: cfg)"), "Site already uses named arguments.");
    }

    [Test]
    public async Task AddConstructorParameter_CallSiteFixups_TargetTypedNew_AddsArgument()
    {
        var caller = """
namespace TestProj;
public class Caller
{
    public Svc Make()
    {
        Svc svc = new(1);
        return svc;
    }
}
""";
        SetFiles(("Svc.cs", SvcSource), ("Caller.cs", caller));

        var result = await CascadeAsync("Svc", new() { ["*"] = "cfg" });

        Assert.That(result.CallSitesUpdated, Is.EqualTo(1));
        Assert.That(ChangeFor(result, "Caller.cs"), Does.Contain("new(1, cfg)"));
    }

    [Test]
    public async Task AddConstructorParameter_CallSiteFixups_DerivedBaseInitializer_AddsArgument()
    {
        var derived = """
namespace TestProj;
public class Derived : Svc
{
    public Derived() : base(1) { }
}
""";
        SetFiles(("Svc.cs", SvcSource), ("Derived.cs", derived));

        var result = await CascadeAsync("Svc", new() { ["*"] = "cfg" });

        Assert.That(result.CallSitesUpdated, Is.EqualTo(1));
        Assert.That(ChangeFor(result, "Derived.cs"), Does.Contain(": base(1, cfg)"));
    }

    [Test]
    public async Task AddConstructorParameter_CallSiteFixups_ThisInitializerInSameFile_MergesIntoOneText()
    {
        var svc = """
namespace TestProj;
public class Config { }
public class Svc
{
    public Svc(int a) { }
    public Svc() : this(7) { }
}
""";
        SetFiles(("Svc.cs", svc));

        // Two instance constructors: the snippet selects Svc(int a), the one the this(...) initializer calls.
        var result = await _signatureEditEngine.AddConstructorParameterWithCallSitesAsync("Svc.cs", "Svc", "config", "Config", new() { ["*"] = "cfg" }, contextSnippet: "public Svc(int a) { }");

        Assert.That(result.Changes, Has.Count.EqualTo(1), "The this(...) site and the class edit share one file, so one text.");
        var text = ChangeFor(result, "Svc.cs");
        Assert.That(text, Does.Contain(": this(7, cfg)"));
        Assert.That(text, Does.Contain("Config config").And.Contain("_config = config"));
    }

    [Test]
    public async Task AddConstructorParameter_CallSiteFixups_NestedCreation_EditsTheInnerConstructorOnly()
    {
        var types = """
namespace TestProj;
public class Config { }
public class Inner
{
    public Inner(int x) { }
}
public class Outer
{
    public Outer(Inner inner) { }
}
""";
        var caller = """
namespace TestProj;
public class Caller
{
    public Outer Make()
    {
        return new Outer(new Inner(1));
    }
}
""";
        SetFiles(("Types.cs", types), ("Caller.cs", caller));

        var result = await CascadeAsync("Inner", new() { ["*"] = "cfg" }, file: "Types.cs");

        Assert.That(result.CallSitesUpdated, Is.EqualTo(1));
        Assert.That(ChangeFor(result, "Caller.cs"), Does.Contain("new Outer(new Inner(1, cfg))"),
            "The argument belongs to Inner's argument list, not the enclosing Outer creation.");
    }

    [Test]
    [Category("UnresolvedConstructorCallSite")] // sentinel:auto-category
    public async Task AddConstructorParameter_CallSiteFixups_UnresolvedWithoutDefault_ReportsSiteKeysAndChangesNothing()
    {
        SetFiles(("Svc.cs", SvcSource), ("Caller.cs", SimpleCaller), ("Other.cs", OtherCaller));

        var ex = await Assert.ThrowsAsync<UnresolvedCallSitesException>(async () =>
        {
            await CascadeAsync("Svc", new() { ["Other.cs:*"] = "cfg" });
        });

        Assert.That(ex.Sites, Has.Count.EqualTo(1));
        Assert.That(ex.Sites[0].FilePath, Does.EndWith("Caller.cs"));
        Assert.That(ex.Sites[0].Line, Is.EqualTo(LineOf(SimpleCaller, "new Svc(1)")));
    }

    [Test]
    public async Task AddConstructorParameter_CallSiteFixups_UnresolvedWithDefaultValue_LeavesSiteOnDefaultAndSucceeds()
    {
        SetFiles(("Svc.cs", SvcSource), ("Caller.cs", SimpleCaller), ("Other.cs", OtherCaller));

        var result = await CascadeAsync("Svc", new() { ["Other.cs:*"] = "cfg" }, defaultValue: "null");

        Assert.That(result.CallSitesUpdated, Is.EqualTo(1));
        Assert.That(result.CallSitesLeftToDefault, Is.EqualTo(1));
        Assert.That(ChangeFor(result, "Other.cs"), Does.Contain("new Svc(3, cfg)"));
        Assert.That(result.Changes.Keys.Select(k => Path.GetFileName(k.ToString())), Does.Not.Contain("Caller.cs"), "The defaulted site must not be rewritten.");
        Assert.That(ChangeFor(result, "Svc.cs"), Does.Contain("Config config = null"));
    }

    [Test]
    public async Task AddConstructorParameter_CallSiteFixups_ExactKeyMatchingNoSite_ThrowsInvalidArgumentListingRealKeys()
    {
        SetFiles(("Svc.cs", SvcSource), ("Caller.cs", SimpleCaller));
        var realLine = LineOf(SimpleCaller, "new Svc(1)");

        var ex = await Assert.ThrowsAsync<InvalidArgumentException>(async () =>
        {
            await CascadeAsync("Svc", new() { [$"Caller.cs:{realLine + 40}"] = "cfg", ["*"] = "cfg" });
        });

        Assert.That(ex.Message, Does.Contain($"Caller.cs:{realLine + 40}"));
        Assert.That(ex.Message, Does.Contain($"Caller.cs:{realLine}"), "The error must name the real site keys so the caller can recover.");
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task ConstructorParameterTool_CallSiteFixups_WithRemove_IsInvalidArgument()
    {
        SetFiles(("Svc.cs", SvcSource));
        var tools = CreateSignatureTools();

        var result = await TestCall.Run(() => tools.ConstructorParameter(reason: "test", filePath: "Svc.cs", operation: AddRemoveViewAction.remove, className: "Svc", paramName: "config", callSiteFixups: new() { ["*"] = "cfg" }, autoStage: true));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task ConstructorParameterTool_CallSiteFixups_UnresolvedSites_ReturnsUnresolvedCallSitesWithKeys()
    {
        SetFiles(("Svc.cs", SvcSource), ("Caller.cs", SimpleCaller), ("Other.cs", OtherCaller));
        var tools = CreateSignatureTools();

        var result = await TestCall.Run(() => tools.ConstructorParameter(reason: "test", filePath: "Svc.cs", operation: AddRemoveViewAction.add, className: "Svc", paramName: "config", paramType: "Config", dryRun: true, callSiteFixups: new() { ["Other.cs:*"] = "cfg" }, autoStage: true));

        Assert.That(!result.IsError, Is.False);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.UnresolvedCallSites));
        Assert.That(result.ErrorData?.StructuredDetail, Is.Not.Null.And.Not.Empty);
        var sites = result.ErrorData!.StructuredDetail!.Cast<UnresolvedConstructorCallSite>().ToList();
        Assert.That(sites.Select(s => (FileName: System.IO.Path.GetFileName(s.FilePath), s.Line)), Does.Contain(("Caller.cs", LineOf(SimpleCaller, "new Svc(1)"))));
    }

    [Test]
    [Category("RefactoringSignatureTools")] // sentinel:auto-category
    public async Task ConstructorParameterTool_CallSiteFixups_DryRun_PassesCompileGateAndWritesNothing()
    {
        SetFiles(("Svc.cs", SvcSource), ("Caller.cs", SimpleCaller));
        var tools = CreateSignatureTools();

        var result = await TestCall.Run(() => tools.ConstructorParameter(reason: "test", filePath: "Svc.cs", operation: AddRemoveViewAction.add, className: "Svc", paramName: "config", paramType: "Config", dryRun: true, callSiteFixups: new() { ["*"] = "new Config()" }, autoStage: true));

        Assert.That(!result.IsError, Is.True, result.ErrorData?.Message + " " + result.ErrorData?.Detail);
        var solution = await _workspaceManager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        var documents = solution.Projects.SelectMany(p => p.Documents).ToList();
        var callerText = (await documents.First(d => d.Name == "Caller.cs").GetTextAsync()).ToString();
        var svcText = (await documents.First(d => d.Name == "Svc.cs").GetTextAsync()).ToString();
        Assert.That(callerText, Does.Not.Contain("new Config()"), "dryRun must not modify the workspace.");
        Assert.That(svcText, Does.Not.Contain("Config config"), "dryRun must not modify the workspace.");
    }
}
