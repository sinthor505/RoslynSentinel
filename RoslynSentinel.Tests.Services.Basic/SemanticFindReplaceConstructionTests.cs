using System.IO;
using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.SemanticReplace;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Services.Core.Vocabulary;
using RoslynSentinel.Tests;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using Microsoft.Extensions.DependencyInjection;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Core.Envelope;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Services.Basic;

/// <summary>
/// Tests for SemanticFindReplace operation replaceConstruction: rewrite object creations of a type
/// into calls to a static factory method, skipping sites the factory cannot take.
/// </summary>
[TestFixture]
[Category("SemanticFindReplaceTools")] // sentinel:auto-category
public class SemanticFindReplaceConstructionTests
{
    private const string WidgetsPath = "ContosoOrders.Core/Cf/Widgets.cs";
    private const string ConsumersPath = "ContosoOrders.Core/Cf/Consumers.cs";
    private const string TestConsumersPath = "ContosoOrders.Tests/CfTests/TestConsumers.cs";

    private const string WidgetType = "T:Cf.Widget";
    private const string CreateFactory = "M:Cf.WidgetFactory.Create(System.Int32,System.String)";
    private const string CreateOneFactory = "M:Cf.WidgetFactory.CreateOne(System.Int32)";
    private const string CreateObjectFactory = "M:Cf.WidgetFactory.CreateObject(System.Int32,System.String)";

    private const string WidgetsSource = """
        namespace Cf;

        public class Widget
        {
            public Widget(int a, string b) { A = a; B = b; }
            public Widget(int a) : this(a, "default") { }
            public int A { get; }
            public string B { get; }
            public int Extra { get; set; }
        }

        public class Gadget
        {
            public int N { get; set; }
        }

        public static class WidgetFactory
        {
            public static Widget Create(int a, string b) => new Widget(a, b);
            public static Widget CreateOne(int a) => new Widget(a);
            public static object CreateObject(int a, string b) => new Widget(a, b);
        }

        public static class GadgetFactory
        {
            public static Gadget Create() => new Gadget();
        }
        """;

    private const string ConsumersSource = """
        namespace Cf;

        public class Consumers
        {
            public Widget Plain() => new Widget(1, "a");
            public Widget Named() => new Widget(b: "n", a: 2);
            public Widget Target()
            {
                Widget w = new(3, "t");
                return w;
            }
            public Widget Shape() => new Widget(4);
            public Widget Init() => new Widget(5, "i") { Extra = 9 };
            public Gadget MakeGadget() => new Gadget() { N = 1 };
        }
        """;

    private const string TestConsumersSource = """
        namespace CfTests;

        public class TestConsumers
        {
            public Cf.Widget Make() => new Cf.Widget(6, "tp");
        }
        """;

    private const string GizmosPath = "ContosoOrders.Core/Cf/Gizmos.cs";
    private const string GizmoConsumersPath = "ContosoOrders.Core/Cf/GizmoConsumers.cs";

    private const string GizmoType = "T:Cf.Gizmo";
    private const string GizmoCreate = "M:Cf.GizmoFactory.Create(System.String,System.Nullable{System.Int32})";
    private const string BagType = "T:Cf.Bag";
    private const string BagCreate = "M:Cf.BagFactory.Create";

    private const string GizmosSource = """
        namespace Cf;

        public class Gizmo
        {
            public Gizmo() : this("default") { }
            public Gizmo(string name) { Name = name; }
            public string Name { get; }
            public int? Size { get; set; }
        }

        public class Bag : System.Collections.Generic.List<int>
        {
        }

        public static class GizmoFactory
        {
            public static Gizmo Create(string name = "default", int? size = null)
            {
                var gizmo = new Gizmo(name);
                gizmo.Size = size;
                return gizmo;
            }
        }

        public static class BagFactory
        {
            public static Bag Create() => new Bag();
        }
        """;

    private IWorkspaceManager _workspaceManager;
    private ValidationEngine _validationEngine;
    private SemanticFindReplaceService _tool;
    private TestSolutionFixture? _fixture;
    private ContosoOrdersInMemory? _memory;

    // Called per test (not from SetUp) so each test picks its manager.
    private void CreateTool(IWorkspaceManager workspaceManager)
    {
        _workspaceManager = workspaceManager;
        _validationEngine = Support.Basic.TestEngines.ValidationEngine(_workspaceManager);
        _tool = new SemanticFindReplaceService(
            new SemanticReplaceEngine(_workspaceManager),
            _validationEngine,
            _workspaceManager,
            NullLogger<SemanticFindReplaceService>.Instance,
            new ValidateAndApplyService(null));
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager?.Dispose();
        _workspaceManager = null!;
        _fixture?.Dispose();
        _fixture = null;
        _memory?.Dispose();
        _memory = null;
    }

    private Task SeedAsync() => SeedInMemoryAsync(
        (WidgetsPath, WidgetsSource),
        (ConsumersPath, ConsumersSource),
        (TestConsumersPath, TestConsumersSource));

    private Task SeedInMemoryAsync(params (string Path, string Content)[] files)
    {
        _memory = ContosoOrdersInMemory.CreateFromSolutionPaths(nullable: true, files);
        CreateTool(_memory.Manager);
        return Task.CompletedTask;
    }

    // Only for the undo test: UndoChange compares and restores the files on disk, which the fake never writes.
    private async Task SeedOnDiskAsync()
    {
        CreateTool(Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance));
        _fixture = new TestSolutionFixture();
        await _fixture.AddFileToSolution(_workspaceManager, WidgetsPath, WidgetsSource, reloadSolution: false);
        await _fixture.AddFileToSolution(_workspaceManager, ConsumersPath, ConsumersSource, reloadSolution: false);
        await _fixture.AddFileToSolution(_workspaceManager, TestConsumersPath, TestConsumersSource, reloadSolution: false);
        await _workspaceManager.LoadSolutionAsync(_fixture.SolutionPath);
    }

    // Committed in-memory text, or the file on disk for the one test that seeds a real solution.
    private string ReadSeeded(string relativePath) =>
        _memory is not null
            ? _memory.ReadText(relativePath)
            : File.ReadAllText(Path.Combine(_fixture!.SolutionDirectory, relativePath));

    private void AssertNothingApplied() =>
        Assert.That(_memory!.Manager.WorkspaceVersion, Is.Zero, "No apply reached the workspace");

    private Task<object> RunAsync(
        SemanticReplaceMode mode, string symbol, string factory, string? projectFilter = null) =>
        _tool.SemanticFindReplaceTool(
            reason: new ToolCallReason("testing replaceConstruction"),
            operation: SemanticReplaceOperation.replaceConstruction,
            symbol: symbol,
            mode: mode,
            factory: factory,
            projectFilter: projectFilter);

    private static JsonElement Data(object result)
    {
        Assert.That(ServiceError.IsError(result), Is.False);
        return JsonSerializer.SerializeToElement(result);
    }

    private static JsonElement FindSite(JsonElement data, string fileName, string before)
    {
        foreach (var site in data.GetProperty("sites").EnumerateArray())
        {
            if (Path.GetFileName(site.GetProperty("FilePath").GetString()) == fileName
                && site.GetProperty("Before").GetString() == before)
            {
                return site;
            }
        }

        Assert.Fail($"No site in {fileName} with before text '{before}'. Sites: {data.GetProperty("sites")}");
        return default;
    }

    private void AssertSeedUnchanged()
    {
        Assert.That(ReadSeeded(WidgetsPath), Is.EqualTo(WidgetsSource));
        Assert.That(ReadSeeded(ConsumersPath), Is.EqualTo(ConsumersSource));
        Assert.That(ReadSeeded(TestConsumersPath), Is.EqualTo(TestConsumersSource));
        if (_memory is not null)
        {
            AssertNothingApplied();
        }
    }

    private Task SeedGizmoFixtureAsync(string consumersSource) =>
        SeedInMemoryAsync((GizmosPath, GizmosSource), (GizmoConsumersPath, consumersSource));

    [Test]
    [Description("An object initializer whose members all map to factory parameters is rewritten to named factory arguments")]
    public async Task ReplaceConstruction_InitializerFullyMapped_PreviewShowsNamedArgumentAndApplyRemovesInitializer()
    {
        var consumers = GizmoConsumersFile("public Gizmo Mapped() => new Gizmo(\"a\") { Size = 3 };");
        await SeedGizmoFixtureAsync(consumers);

        var preview = Data(await RunAsync(SemanticReplaceMode.preview, GizmoType, GizmoCreate));
        var site = FindSite(preview, "GizmoConsumers.cs", "new Gizmo(\"a\") { Size = 3 }");
        Assert.That(site.GetProperty("After").GetString(), Is.EqualTo("GizmoFactory.Create(\"a\", size: 3)"));
        Assert.That(site.GetProperty("UnsupportedReason").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(ReadSeeded(GizmoConsumersPath), Is.EqualTo(consumers), "Preview writes nothing");
        AssertNothingApplied();

        var data = Data(await RunAsync(SemanticReplaceMode.apply, GizmoType, GizmoCreate));
        Assert.That(data.GetProperty("rewritten").GetInt32(), Is.EqualTo(1));
        Assert.That(ReadSeeded(GizmoConsumersPath), Is.EqualTo(
            GizmoConsumersFile("public Gizmo Mapped() => GizmoFactory.Create(\"a\", size: 3);")));
        Assert.That(ReadSeeded(GizmoConsumersPath), Does.Not.Contain("{ Size"), "The initializer braces are gone");
    }

    [Test]
    [Description("An initializer member with no matching unbound factory parameter skips the site, names the member and leaves the file unchanged")]
    public async Task ReplaceConstruction_InitializerMemberWithoutFactoryParameter_SkipsSiteAndNamesMember()
    {
        var consumers = GizmoConsumersFile("public Gizmo Unmapped() => new Gizmo(\"b\") { Weight = 2 };");
        await SeedGizmoFixtureAsync(consumers);

        var preview = Data(await RunAsync(SemanticReplaceMode.preview, GizmoType, GizmoCreate));
        var site = FindSite(preview, "GizmoConsumers.cs", "new Gizmo(\"b\") { Weight = 2 }");
        Assert.That(site.GetProperty("UnsupportedReason").GetString(), Does.Contain("'Weight'"));
        Assert.That(site.GetProperty("After").GetString(), Is.EqualTo("new Gizmo(\"b\") { Weight = 2 }"));
        Assert.That(preview.GetProperty("rewritten").GetInt32(), Is.EqualTo(0));

        var applied = Data(await RunAsync(SemanticReplaceMode.apply, GizmoType, GizmoCreate));
        Assert.That(applied.GetProperty("rewritten").GetInt32(), Is.EqualTo(0));
        Assert.That(applied.TryGetProperty("changeId", out _), Is.False, "Nothing rewritten means no changeId");
        Assert.That(ReadSeeded(GizmoConsumersPath), Is.EqualTo(consumers));
        AssertNothingApplied();
    }

    [Test]
    [Description("A collection initializer site is skipped with a reason naming collection initializers and the file is unchanged")]
    public async Task ReplaceConstruction_CollectionInitializer_SkipsSiteWithReason()
    {
        var consumers = GizmoConsumersFile("public Bag Full() => new Bag { 1, 2 };");
        await SeedGizmoFixtureAsync(consumers);

        var data = Data(await RunAsync(SemanticReplaceMode.preview, BagType, BagCreate));
        var site = FindSite(data, "GizmoConsumers.cs", "new Bag { 1, 2 }");
        Assert.That(site.GetProperty("UnsupportedReason").GetString(), Does.Contain("collection initializer"));
        Assert.That(data.GetProperty("rewritten").GetInt32(), Is.EqualTo(0));
        Assert.That(ReadSeeded(GizmoConsumersPath), Is.EqualTo(consumers));
        AssertNothingApplied();
    }

    [Test]
    [Description("A creation nested inside a rewritten initializer site is reported as skipped, not rewritten, and the outer rewrite keeps the inner text")]
    public async Task ReplaceConstruction_NestedInnerSiteInsideInitializerSite_IsReportedSkippedNotRewritten()
    {
        var consumers = GizmoConsumersFile("public Gizmo Nested() => new Gizmo(\"a\") { Size = new Gizmo(\"b\").Size };");
        await SeedGizmoFixtureAsync(consumers);

        var preview = Data(await RunAsync(SemanticReplaceMode.preview, GizmoType, GizmoCreate));
        var inner = FindSite(preview, "GizmoConsumers.cs", "new Gizmo(\"b\")");
        Assert.That(inner.GetProperty("UnsupportedReason").GetString(), Does.Contain("nested"));

        var data = Data(await RunAsync(SemanticReplaceMode.apply, GizmoType, GizmoCreate));
        Assert.That(data.GetProperty("rewritten").GetInt32(), Is.EqualTo(1));
        Assert.That(ReadSeeded(GizmoConsumersPath), Is.EqualTo(
            GizmoConsumersFile("public Gizmo Nested() => GizmoFactory.Create(\"a\", size: new Gizmo(\"b\").Size);")));
    }

    [Test]
    [Description("An object initializer without an argument list is rewritten to a factory call with only the named arguments")]
    public async Task ReplaceConstruction_InitializerWithoutArgumentList_IsRewritten()
    {
        var consumers = GizmoConsumersFile("public Gizmo Bare() => new Gizmo { Size = 3 };");
        await SeedGizmoFixtureAsync(consumers);

        var preview = Data(await RunAsync(SemanticReplaceMode.preview, GizmoType, GizmoCreate));
        var site = FindSite(preview, "GizmoConsumers.cs", "new Gizmo { Size = 3 }");
        Assert.That(site.GetProperty("After").GetString(), Is.EqualTo("GizmoFactory.Create(size: 3)"));
        Assert.That(site.GetProperty("UnsupportedReason").ValueKind, Is.EqualTo(JsonValueKind.Null));

        var data = Data(await RunAsync(SemanticReplaceMode.apply, GizmoType, GizmoCreate));
        Assert.That(data.GetProperty("rewritten").GetInt32(), Is.EqualTo(1));
        Assert.That(ReadSeeded(GizmoConsumersPath), Is.EqualTo(
            GizmoConsumersFile("public Gizmo Bare() => GizmoFactory.Create(size: 3);")));
    }

    [Test]
    [Description("Skipped sites are listed at most three per reason; skippedSitesNotListed counts the rest and skipped stays the full count")]
    public async Task ReplaceConstruction_ManySkippedSitesForOneReason_CapsListedSites()
    {
        var consumers = GizmoConsumersFile(
            "public Gizmo S1() => new Gizmo(\"c\") { Weight = 1 };",
            "public Gizmo S2() => new Gizmo(\"c\") { Weight = 1 };",
            "public Gizmo S3() => new Gizmo(\"c\") { Weight = 1 };",
            "public Gizmo S4() => new Gizmo(\"c\") { Weight = 1 };");
        await SeedGizmoFixtureAsync(consumers);

        var data = Data(await RunAsync(SemanticReplaceMode.preview, GizmoType, GizmoCreate));

        // Four consumer sites share the 'Weight' reason; the factory's own creation is a second skipped reason.
        Assert.That(data.GetProperty("rewritten").GetInt32(), Is.EqualTo(0));
        Assert.That(data.GetProperty("skipped").GetInt32(), Is.EqualTo(5), "Full count: four 'Weight' sites plus the factory's own creation");
        Assert.That(data.GetProperty("skippedSitesNotListed").GetInt32(), Is.EqualTo(1));
        var listedWeightSites = data.GetProperty("sites").EnumerateArray()
            .Count(s => (s.GetProperty("UnsupportedReason").GetString() ?? string.Empty).Contains("'Weight'"));
        Assert.That(listedWeightSites, Is.EqualTo(3));
        Assert.That(ReadSeeded(GizmoConsumersPath), Is.EqualTo(consumers));
        AssertNothingApplied();
    }

    [Test]
    [Description("Preview lists rewritten and skipped sites with reasons and writes nothing")]
    public async Task ReplaceConstruction_Preview_ListsRewrittenAndSkippedSitesWithoutWriting()
    {
        await SeedAsync();

        var data = Data(await RunAsync(SemanticReplaceMode.preview, WidgetType, CreateFactory));

        Assert.That(data.GetProperty("mode").GetString(), Is.EqualTo("preview"));
        Assert.That(data.GetProperty("rewritten").GetInt32(), Is.EqualTo(4));
        Assert.That(data.GetProperty("skipped").GetInt32(), Is.EqualTo(5));

        // Plain, named-argument, target-typed and cross-namespace sites are rewritten.
        var plain = FindSite(data, "Consumers.cs", "new Widget(1, \"a\")");
        Assert.That(plain.GetProperty("After").GetString(), Is.EqualTo("WidgetFactory.Create(1, \"a\")"));
        Assert.That(plain.GetProperty("UnsupportedReason").ValueKind, Is.EqualTo(JsonValueKind.Null));
        Assert.That(plain.GetProperty("Line").GetInt32(), Is.GreaterThan(0));

        var named = FindSite(data, "Consumers.cs", "new Widget(b: \"n\", a: 2)");
        Assert.That(named.GetProperty("After").GetString(), Is.EqualTo("WidgetFactory.Create(b: \"n\", a: 2)"));

        var target = FindSite(data, "Consumers.cs", "new(3, \"t\")");
        Assert.That(target.GetProperty("After").GetString(), Is.EqualTo("WidgetFactory.Create(3, \"t\")"));

        var otherNamespace = FindSite(data, "TestConsumers.cs", "new Cf.Widget(6, \"tp\")");
        Assert.That(otherNamespace.GetProperty("After").GetString(), Is.EqualTo("Cf.WidgetFactory.Create(6, \"tp\")"));

        // Shape mismatch, initializer and the factory's own type are skipped with a reason.
        var shape = FindSite(data, "Consumers.cs", "new Widget(4)");
        Assert.That(shape.GetProperty("UnsupportedReason").GetString(), Does.Contain("argument shape does not match"));
        Assert.That(shape.GetProperty("After").GetString(), Is.EqualTo("new Widget(4)"));

        var init = FindSite(data, "Consumers.cs", "new Widget(5, \"i\") { Extra = 9 }");
        Assert.That(init.GetProperty("UnsupportedReason").GetString(), Does.Contain("initializer"));

        var inFactory = FindSite(data, "Widgets.cs", "new Widget(a, b)");
        Assert.That(inFactory.GetProperty("UnsupportedReason").GetString(), Does.Contain("factory's containing type"));

        AssertSeedUnchanged();
    }

    [Test]
    [Description("Apply rewrites matching sites, leaves skipped sites and the factory body untouched")]
    public async Task ReplaceConstruction_Apply_RewritesMatchingSitesAndLeavesSkippedOnes()
    {
        await SeedAsync();

        var result = await RunAsync(SemanticReplaceMode.apply, WidgetType, CreateFactory);
        var data = Data(result);

        Assert.That(data.GetProperty("mode").GetString(), Is.EqualTo("apply"));
        Assert.That(data.GetProperty("changeId").GetString(), Is.Not.Empty);
        Assert.That(data.GetProperty("rewritten").GetInt32(), Is.EqualTo(4));
        Assert.That(data.GetProperty("skipped").GetInt32(), Is.EqualTo(5));
        Assert.That(data.GetProperty("filesChanged").GetInt32(), Is.EqualTo(2));

        var expectedConsumers = ConsumersSource
            .Replace("new Widget(1, \"a\")", "WidgetFactory.Create(1, \"a\")")
            .Replace("new Widget(b: \"n\", a: 2)", "WidgetFactory.Create(b: \"n\", a: 2)")
            .Replace("new(3, \"t\")", "WidgetFactory.Create(3, \"t\")");
        Assert.That(ReadSeeded(ConsumersPath), Is.EqualTo(expectedConsumers));
        Assert.That(ReadSeeded(TestConsumersPath), Is.EqualTo(
            TestConsumersSource.Replace("new Cf.Widget(6, \"tp\")", "Cf.WidgetFactory.Create(6, \"tp\")")));
        Assert.That(ReadSeeded(WidgetsPath), Is.EqualTo(WidgetsSource), "The factory's own type is never rewritten");
    }

    [Test]
    [Description("Apply returns a changeId that UndoChange reverts")]
    public async Task ReplaceConstruction_ApplyThenUndoChange_RestoresOriginalFiles()
    {
        await SeedOnDiskAsync();

        var data = Data(await RunAsync(SemanticReplaceMode.apply, WidgetType, CreateFactory));
        var changeId = data.GetProperty("changeId").GetString()!;
        Assert.That(ReadSeeded(ConsumersPath), Is.Not.EqualTo(ConsumersSource));

        using var provider = Support.Basic.TestTools.ToolContainer(_workspaceManager);
        var editImpl = new WorkspaceFileEditService(
            _workspaceManager,
           provider.GetRequiredService<WorkspaceReadNavigationService>(),
            NullLogger.Instance,
            _validationEngine,
            provider.GetRequiredService<SymbolNavigationEngine>(),
            editEffectIndexProvider: _workspaceManager.EditAttribution,
            editAttributionLedgerProvider: _workspaceManager.EditAttribution);
        var undo = await editImpl.UndoChange(new ToolCallReason("testing undo of replaceConstruction"), changeId);

        Assert.That(ServiceError.IsError(undo), Is.False);
        AssertSeedUnchanged();
    }

    [Test]
    [Description("A constructor docCommentId restricts matching to that overload")]
    public async Task ReplaceConstruction_ConstructorSymbol_OnlyRewritesThatOverload()
    {
        await SeedAsync();

        var data = Data(await RunAsync(SemanticReplaceMode.apply, "M:Cf.Widget.#ctor(System.Int32)", CreateOneFactory));

        Assert.That(data.GetProperty("rewritten").GetInt32(), Is.EqualTo(1));
        Assert.That(data.GetProperty("skipped").GetInt32(), Is.EqualTo(1), "The creation inside CreateOne itself is skipped");
        var expectedConsumers = ConsumersSource.Replace("new Widget(4)", "WidgetFactory.CreateOne(4)");
        Assert.That(ReadSeeded(ConsumersPath), Is.EqualTo(expectedConsumers));
        Assert.That(ReadSeeded(ConsumersPath), Does.Contain("new Widget(1, \"a\")"), "Other overloads are untouched");
        Assert.That(ReadSeeded(TestConsumersPath), Is.EqualTo(TestConsumersSource));
    }

    [Test]
    [Description("projectFilter limits rewriting to the named project")]
    public async Task ReplaceConstruction_ProjectFilter_OnlyRewritesNamedProject()
    {
        await SeedAsync();

        // Control: unfiltered, the excluded project has sites that would be rewritten.
        var unfiltered = Data(await RunAsync(SemanticReplaceMode.preview, WidgetType, CreateFactory));
        FindSite(unfiltered, "Consumers.cs", "new Widget(1, \"a\")");
        Assert.That(unfiltered.GetProperty("rewritten").GetInt32(), Is.EqualTo(4));

        var data = Data(await RunAsync(SemanticReplaceMode.apply, WidgetType, CreateFactory, "ContosoOrders.Tests"));

        Assert.That(data.GetProperty("rewritten").GetInt32(), Is.EqualTo(1));
        Assert.That(data.GetProperty("skipped").GetInt32(), Is.EqualTo(0));
        Assert.That(ReadSeeded(TestConsumersPath), Is.EqualTo(
            TestConsumersSource.Replace("new Cf.Widget(6, \"tp\")", "Cf.WidgetFactory.Create(6, \"tp\")")));
        Assert.That(ReadSeeded(ConsumersPath), Is.EqualTo(ConsumersSource), "Sites in other projects are untouched");
        Assert.That(ReadSeeded(WidgetsPath), Is.EqualTo(WidgetsSource));
    }

    [Test]
    [Description("An unknown projectFilter is refused with an InvalidArgument naming the parameter")]
    public async Task ReplaceConstruction_UnknownProjectFilter_ReturnsInvalidArgument()
    {
        await SeedAsync();

        var error = await ServiceError.ExpectAsync(() => RunAsync(SemanticReplaceMode.apply, WidgetType, CreateFactory, "NoSuchProject"));

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(error.Message, Does.Contain("projectFilter"));
        Assert.That(error.Message, Does.Contain("ContosoOrders.Core"));
        AssertSeedUnchanged();
    }

    [Test]
    [Description("A factory whose return type is not assignable to the constructed type refuses the whole operation")]
    public async Task ReplaceConstruction_FactoryReturnTypeNotAssignable_RefusesAndWritesNothing()
    {
        await SeedAsync();

        var error = await ServiceError.ExpectAsync(() => RunAsync(SemanticReplaceMode.apply, WidgetType, CreateObjectFactory));

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(error.Message, Does.Contain("factory:"));
        Assert.That(error.Message, Does.Contain("not implicitly assignable"));
        Assert.That(error.Message, Does.Contain(CreateFactory), "The message offers a correct factory id");
        AssertSeedUnchanged();
    }

    [Test]
    [Description("A generic target rewrites each constructed site the factory's return type is assignable to and skips the others")]
    public async Task ReplaceConstruction_GenericTargetWithDerivedFactory_RewritesAssignableSitesAndSkipsOthers()
    {
        const string listType = "T:System.Collections.Generic.List`1";
        var consumers = GizmoConsumersFile(
            "public System.Collections.Generic.List<int> Ints() => new System.Collections.Generic.List<int>();",
            "public System.Collections.Generic.List<string> Strings() => new System.Collections.Generic.List<string>();");
        await SeedGizmoFixtureAsync(consumers);

        var preview = Data(await RunAsync(SemanticReplaceMode.preview, listType, BagCreate));
        var intSite = FindSite(preview, "GizmoConsumers.cs", "new System.Collections.Generic.List<int>()");
        Assert.That(intSite.GetProperty("After").GetString(), Is.EqualTo("BagFactory.Create()"));
        Assert.That(intSite.GetProperty("UnsupportedReason").ValueKind, Is.EqualTo(JsonValueKind.Null));
        var stringSite = FindSite(preview, "GizmoConsumers.cs", "new System.Collections.Generic.List<string>()");
        Assert.That(stringSite.GetProperty("UnsupportedReason").GetString(), Does.Contain("assignable"));
        Assert.That(ReadSeeded(GizmoConsumersPath), Is.EqualTo(consumers), "Preview writes nothing");

        var data = Data(await RunAsync(SemanticReplaceMode.apply, listType, BagCreate));
        Assert.That(data.GetProperty("rewritten").GetInt32(), Is.EqualTo(1));
        Assert.That(ReadSeeded(GizmoConsumersPath), Is.EqualTo(GizmoConsumersFile(
            "public System.Collections.Generic.List<int> Ints() => BagFactory.Create();",
            "public System.Collections.Generic.List<string> Strings() => new System.Collections.Generic.List<string>();")));
    }

    [Test]
    [Description("A generic target with a factory whose return type is unrelated to the generic type refuses the whole operation")]
    public async Task ReplaceConstruction_GenericTargetWithUnrelatedFactory_RefusesAndWritesNothing()
    {
        const string listType = "T:System.Collections.Generic.List`1";
        var consumers = GizmoConsumersFile(
            "public System.Collections.Generic.List<int> Ints() => new System.Collections.Generic.List<int>();");
        await SeedGizmoFixtureAsync(consumers);

        var error = await ServiceError.ExpectAsync(() => RunAsync(SemanticReplaceMode.apply, listType, GizmoCreate));

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(error.Message, Does.Contain("neither"));
        Assert.That(ReadSeeded(GizmoConsumersPath), Is.EqualTo(consumers));
        AssertNothingApplied();
    }

    [Test]
    [Description("Apply with nothing rewritable writes nothing and issues no changeId")]
    public async Task ReplaceConstruction_ApplyWithNothingToRewrite_ReportsSkippedSitesWithoutChangeId()
    {
        await SeedAsync();

        var data = Data(await RunAsync(SemanticReplaceMode.apply, "T:Cf.Gadget", "M:Cf.GadgetFactory.Create"));

        Assert.That(data.GetProperty("rewritten").GetInt32(), Is.EqualTo(0));
        Assert.That(data.GetProperty("skipped").GetInt32(), Is.EqualTo(2));
        Assert.That(data.GetProperty("filesChanged").GetInt32(), Is.EqualTo(0));
        Assert.That(data.TryGetProperty("changeId", out _), Is.False);
        AssertSeedUnchanged();
    }

    [Test]
    [Description("An unknown symbol returns NotFound naming the symbol parameter")]
    public async Task ReplaceConstruction_UnknownSymbol_ReturnsNotFound()
    {
        await SeedAsync();

        var error = await ServiceError.ExpectAsync(() => RunAsync(SemanticReplaceMode.preview, "T:Cf.Nope", CreateFactory));

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(error.Message, Does.Contain("symbol:"));
    }

    [Test]
    [Description("Missing per-operation parameters return InvalidArgument naming the parameter")]
    public async Task SemanticFindReplace_MissingOperationParameter_ReturnsInvalidArgument()
    {
        CreateTool(FakeWorkspaceManager.ReadWrite());

        var noFactory = await ServiceError.ExpectAsync(() => _tool.SemanticFindReplaceTool(
            reason: new ToolCallReason("testing missing factory"),
            operation: SemanticReplaceOperation.replaceConstruction,
            symbol: WidgetType,
            mode: SemanticReplaceMode.preview));
        Assert.That(noFactory.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(noFactory.Message, Does.Contain("factory"));

        var noNewName = await ServiceError.ExpectAsync(() => _tool.SemanticFindReplaceTool(
            reason: new ToolCallReason("testing missing newName"),
            operation: SemanticReplaceOperation.invertBoolean,
            symbol: "P:C.IsSuccess",
            mode: SemanticReplaceMode.preview));
        Assert.That(noNewName.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(noNewName.Message, Does.Contain("newName"));
    }

    [Test]
    public async Task SemanticFindReplace_ReceiverOnAnotherOperation_ReturnsInvalidArgument()
    {
        CreateTool(FakeWorkspaceManager.ReadWrite());

        var refused = await ServiceError.ExpectAsync(() => _tool.SemanticFindReplaceTool(
            reason: new ToolCallReason("testing receiver on another operation"),
            operation: SemanticReplaceOperation.replaceConstruction,
            symbol: WidgetType,
            mode: SemanticReplaceMode.preview,
            factory: "M:Cf.F.Create",
            receiver: "{receiver}"));
        Assert.That(refused.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    private static string GizmoConsumersFile(params string[] members) =>
    "namespace Cf;\r\n\r\npublic class GizmoConsumers\r\n{\r\n"
    + string.Concat(members.Select(m => "    " + m + "\r\n"))
    + "}\r\n";

    // ── replaceInvocation ──────────────────────────────────────────────────

    private const string CalleesPath = "ContosoOrders.Core/Inv/Callees.cs";

    private const string CallersPath = "ContosoOrders.Core/Inv/Callers.cs";

    private const string TestsTargetPath = "ContosoOrders.Tests/InvTests/Targets.cs";

    private const string OldAdd = "M:Inv.Lib.Old.Add(System.Int32,System.Int32)";

    private const string NewAdd = "M:Inv.Lib.New.Add(System.Int32,System.Int32)";

    private const string CalleesSource = """
        namespace Inv.Lib;

        public static class Old
        {
            public static int Add(int left, int right = 2) => left + right;
            public static T Echo<T>(T value) => value;
            public static int Wide(long value) => 0;
            public static int Twice(this int value) => value * 2;
            public static void Shape(int a, int b) { }
            public static void Text(string a) { }
        }

        public static class New
        {
            public static int Add(int left, int right = 2) => Old.Add(left, right);
            public static int Swapped(int right, int left = 2) => 0;
            public static T Echo<T>(T value) => value;
            public static int Wide(long value) => 0;
            public static int Wide(int value) => 1;
            public static int Double(int value) => value * 2;
            private static int Hidden(int left, int right = 2) => 0;
        }

        public class Mismatch
        {
            public static void Count(int a) { }
            public static void Type(int a, long b) { }
            public static void Ref(int a, ref int b) { }
            public static void Out(int a, out int b) { b = 0; }
            public static void Params(string[] a) { }
            public static void ParamsArray(params string[] a) { }
            public static void Optional(int a, int b = 1) { }
            public static void Arity<T>(int a, int b) { }
            public static int Returns(int a, int b) => 0;
            public void Instance(int a, int b) { }
            public static int AddOtherDefault(int left, int right = 3) => 0;
        }
        """;

    private const string CallersSource = """
        using static Inv.Lib.Old;

        namespace App;

        public class Callers
        {
            public int Bare() => Add(1);
            public int Nested() => Inv.Lib.Old.Add(1, Add(2, 3));
            public int Named() => Inv.Lib.Old.Add(right: 5, left: 4);
            public System.Func<int, int, int> Group() => Inv.Lib.Old.Add;
            public string Name() => nameof(Inv.Lib.Old.Add);
        }
        """;

    private Task SeedInvocationAsync(string callersSource, params (string Path, string Content)[] extra) =>
        SeedInMemoryAsync([(CalleesPath, CalleesSource), (CallersPath, callersSource), .. extra]);

    private static string CallersFile(params string[] members) =>
        "namespace App;\n\npublic class Callers\n{\n    " + string.Join("\n    ", members) + "\n}\n";

    private Task<object> RunInvocationAsync(
        SemanticReplaceMode mode, string symbol, string? factory, string? projectFilter = null) =>
        _tool.SemanticFindReplaceTool(
            reason: new ToolCallReason("testing replaceInvocation"),
            operation: SemanticReplaceOperation.replaceInvocation,
            symbol: symbol,
            mode: mode,
            factory: factory,
            projectFilter: projectFilter);

    private static void AssertSkipped(JsonElement data, string before)
    {
        var site = FindSite(data, "Callers.cs", before);
        Assert.That(site.GetProperty("UnsupportedReason").ValueKind, Is.EqualTo(JsonValueKind.String), before);
        Assert.That(site.GetProperty("After").GetString(), Is.EqualTo(before));
    }

    [Test]
    [Description("Bare using-static, qualified, nested and named calls are rewritten and qualified; method group, nameof and the call inside the target are skipped")]
    public async Task ReplaceInvocation_PreviewThenApply_RewritesCallsAndSkipsOtherUses()
    {
        await SeedInvocationAsync(CallersSource);

        var preview = Data(await RunInvocationAsync(SemanticReplaceMode.preview, OldAdd, NewAdd));
        Assert.That(preview.GetProperty("rewritten").GetInt32(), Is.EqualTo(4));
        Assert.That(preview.GetProperty("skipped").GetInt32(), Is.EqualTo(3));
        AssertSkipped(preview, "Inv.Lib.Old.Add");
        var recursive = FindSite(preview, "Callees.cs", "Old.Add(left, right)");
        Assert.That(recursive.GetProperty("UnsupportedReason").ValueKind, Is.EqualTo(JsonValueKind.String));
        Assert.That(ReadSeeded(CallersPath), Is.EqualTo(CallersSource), "Preview writes nothing");
        AssertNothingApplied();

        var data = Data(await RunInvocationAsync(SemanticReplaceMode.apply, OldAdd, NewAdd));
        Assert.That(data.GetProperty("rewritten").GetInt32(), Is.EqualTo(4));
        Assert.That(data.GetProperty("filesChanged").GetInt32(), Is.EqualTo(1));
        Assert.That(ReadSeeded(CallersPath), Is.EqualTo(CallersSource
            .Replace("=> Add(1);", "=> Inv.Lib.New.Add(1);")
            .Replace("Inv.Lib.Old.Add(1, Add(2, 3))", "Inv.Lib.New.Add(1, Inv.Lib.New.Add(2, 3))")
            .Replace("Inv.Lib.Old.Add(right:", "Inv.Lib.New.Add(right:")));
        Assert.That(ReadSeeded(CalleesPath), Is.EqualTo(CalleesSource));
    }

    [Test]
    [Description("An XML doc cref to the source is listed as a skipped site and left unchanged")]
    public async Task ReplaceInvocation_CrefToSource_IsListedAndNotRewritten()
    {
        var callers = CallersFile(
            "/// <summary>See <see cref=\"Inv.Lib.Old.Add\"/>.</summary>",
            "public int Positional() => Inv.Lib.Old.Add(1, 2);");
        await SeedInvocationAsync(callers);

        var data = Data(await RunInvocationAsync(SemanticReplaceMode.apply, OldAdd, NewAdd));

        AssertSkipped(data, "Inv.Lib.Old.Add");
        Assert.That(data.GetProperty("rewritten").GetInt32(), Is.EqualTo(1));
        Assert.That(ReadSeeded(CallersPath), Is.EqualTo(callers.Replace("=> Inv.Lib.Old.Add(1, 2)", "=> Inv.Lib.New.Add(1, 2)")));
    }

    [Test]
    [Description("A named argument whose name sits at another position on the target is skipped; the positional call is rewritten")]
    public async Task ReplaceInvocation_TargetParameterNamesDiffer_SkipsNamedCallOnly()
    {
        var callers = CallersFile(
            "public int Positional() => Inv.Lib.Old.Add(1, 2);",
            "public int Named() => Inv.Lib.Old.Add(left: 1, right: 2);");
        await SeedInvocationAsync(callers);

        var data = Data(await RunInvocationAsync(SemanticReplaceMode.apply, OldAdd, "M:Inv.Lib.New.Swapped(System.Int32,System.Int32)"));

        AssertSkipped(data, "Inv.Lib.Old.Add(left: 1, right: 2)");
        Assert.That(ReadSeeded(CallersPath), Is.EqualTo(callers.Replace("Old.Add(1, 2)", "New.Swapped(1, 2)")));
    }

    [Test]
    [Description("Explicit type arguments carry over and the using directive in scope shortens the qualifier")]
    public async Task ReplaceInvocation_ExplicitTypeArguments_AreKept()
    {
        var callers = "using Inv.Lib;\n\n" + CallersFile("public int Generic() => Old.Echo<int>(7);", "public int Inferred() => Old.Echo(8);");
        await SeedInvocationAsync(callers);

        var data = Data(await RunInvocationAsync(SemanticReplaceMode.apply, "M:Inv.Lib.Old.Echo``1(``0)", "M:Inv.Lib.New.Echo``1(``0)"));

        Assert.That(data.GetProperty("rewritten").GetInt32(), Is.EqualTo(2));
        Assert.That(ReadSeeded(CallersPath), Is.EqualTo(callers.Replace("Old.Echo", "New.Echo")));
    }

    [Test]
    [Description("Extension-method syntax is skipped; the static form of the same method is rewritten")]
    public async Task ReplaceInvocation_ExtensionSyntax_FactoryNotExtension_IsSkipped()
    {
        var callers = "using Inv.Lib;\n\n" + CallersFile("public int Reduced() => 5.Twice();", "public int Static() => Old.Twice(6);");
        await SeedInvocationAsync(callers);

        var data = Data(await RunInvocationAsync(SemanticReplaceMode.apply, "M:Inv.Lib.Old.Twice(System.Int32)", "M:Inv.Lib.New.Double(System.Int32)"));

        AssertSkipped(data, "5.Twice()");
        Assert.That(ReadSeeded(CallersPath), Is.EqualTo(callers.Replace("Old.Twice(6)", "New.Double(6)")));
    }

    private const string ExtCalleesPath = "ContosoOrders.Core/Inv/ExtCallees.cs";

    private const string ExtCalleesSource = """
        namespace Inv.Ext;

        public static class Old
        {
            public static int Twice(this int value) => value * 2;
        }

        public static class New
        {
            public static int Double(this int value) => value * 2;
        }
        """;

    [Test]
    [Description("An extension-syntax call whose source and factory are both extension methods is retargeted by name; the receiver and arguments stay as written")]
    public async Task ReplaceInvocation_ExtensionSyntax_ExtensionFactory_RewritesCall()
    {
        var callers = "using Inv.Ext;\n\n" + CallersFile("public int Reduced() => 5.Twice();", "public int Static() => Old.Twice(6);");
        await SeedInvocationAsync(callers, (ExtCalleesPath, ExtCalleesSource));

        var preview = Data(await RunInvocationAsync(SemanticReplaceMode.preview, "M:Inv.Ext.Old.Twice(System.Int32)", "M:Inv.Ext.New.Double(System.Int32)"));
        Assert.That(preview.GetProperty("rewritten").GetInt32(), Is.EqualTo(2));
        Assert.That(ReadSeeded(CallersPath), Is.EqualTo(callers), "Preview writes nothing");

        var data = Data(await RunInvocationAsync(SemanticReplaceMode.apply, "M:Inv.Ext.Old.Twice(System.Int32)", "M:Inv.Ext.New.Double(System.Int32)"));

        Assert.That(data.GetProperty("rewritten").GetInt32(), Is.EqualTo(2));
        Assert.That(ReadSeeded(CallersPath), Is.EqualTo(callers.Replace("5.Twice()", "5.Double()").Replace("Old.Twice(6)", "New.Double(6)")));
        Assert.That(ReadSeeded(ExtCalleesPath), Is.EqualTo(ExtCalleesSource));
    }

    [Test]
    [Description("A site where another overload of the target would win is skipped and nothing is written")]
    public async Task ReplaceInvocation_CompetingOverload_SkipsSiteWithoutChangeId()
    {
        var callers = CallersFile("public int Narrow() => Inv.Lib.Old.Wide(1);");
        await SeedInvocationAsync(callers);

        var data = Data(await RunInvocationAsync(SemanticReplaceMode.apply, "M:Inv.Lib.Old.Wide(System.Int64)", "M:Inv.Lib.New.Wide(System.Int64)"));

        AssertSkipped(data, "Inv.Lib.Old.Wide(1)");
        Assert.That(data.TryGetProperty("changeId", out _), Is.False);
        Assert.That(ReadSeeded(CallersPath), Is.EqualTo(callers));
        AssertNothingApplied();
    }

    [Test]
    [Description("A target that is private, or declared in a project the call site does not reference, skips the call site; a call in the target's own type is still rewritten, so the sibling file is written only when it lies in that type")]
    [TestCase("M:Inv.Lib.New.Hidden(System.Int32,System.Int32)", true)]
    [TestCase("M:InvTests.Targets.Add(System.Int32,System.Int32)", false)]
    public async Task ReplaceInvocation_TargetNotReachable_SkipsSite(string target, bool siblingIsRewritten)
    {
        var callers = CallersFile("public int Call() => Inv.Lib.Old.Add(1);");
        await SeedInvocationAsync(callers, (TestsTargetPath,
            "namespace InvTests;\n\npublic static class Targets\n{\n    public static int Add(int left, int right = 2) => 0;\n}\n"));

        var data = Data(await RunInvocationAsync(SemanticReplaceMode.apply, OldAdd, target, "ContosoOrders.Core"));

        AssertSkipped(data, "Inv.Lib.Old.Add(1)");
        Assert.That(ReadSeeded(CallersPath), Is.EqualTo(callers));
        if (siblingIsRewritten)
            Assert.That(ReadSeeded(CalleesPath), Does.Contain("Hidden(left, right)"));
        else
            AssertNothingApplied();
    }

    // SIGNAL-GAP: every refusal below carries TargetIneligible only; which difference was found is message text.
    [Test]
    [Description("A signature difference or a non-static method refuses the whole request")]
    [TestCase("Shape(System.Int32,System.Int32)", "Count(System.Int32)")]
    [TestCase("Shape(System.Int32,System.Int32)", "Type(System.Int32,System.Int64)")]
    [TestCase("Shape(System.Int32,System.Int32)", "Ref(System.Int32,System.Int32@)")]
    [TestCase("Shape(System.Int32,System.Int32)", "Out(System.Int32,System.Int32@)")]
    [TestCase("Shape(System.Int32,System.Int32)", "Optional(System.Int32,System.Int32)")]
    [TestCase("Shape(System.Int32,System.Int32)", "Arity``1(System.Int32,System.Int32)")]
    [TestCase("Shape(System.Int32,System.Int32)", "Returns(System.Int32,System.Int32)")]
    [TestCase("Shape(System.Int32,System.Int32)", "Instance(System.Int32,System.Int32)")]
    [TestCase("Add(System.Int32,System.Int32)", "AddOtherDefault(System.Int32,System.Int32)")]
    public async Task ReplaceInvocation_IneligibleTarget_IsRefused(string source, string target)
    {
        var callers = CallersFile("public void Call() => Inv.Lib.Old.Shape(1, 2);");
        await SeedInvocationAsync(callers);

        var error = await ServiceError.ExpectAsync(() => RunInvocationAsync(SemanticReplaceMode.apply, "M:Inv.Lib.Old." + source, "M:Inv.Lib.Mismatch." + target));

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(ReadSeeded(CallersPath), Is.EqualTo(callers));
        AssertNothingApplied();
    }

    [Test]
    [Description("A target that differs only in 'params', or a non-static source method, is refused")]
    [TestCase("ParamsArray(System.String[])", "Params(System.String[])")]
    [TestCase("Instance(System.Int32,System.Int32)", "Out(System.Int32,System.Int32@)")]
    public async Task ReplaceInvocation_ParamsOrInstanceSource_IsRefused(string source, string target)
    {
        await SeedInvocationAsync(CallersFile());

        var error = await ServiceError.ExpectAsync(() => RunInvocationAsync(SemanticReplaceMode.preview, "M:Inv.Lib.Mismatch." + source, "M:Inv.Lib.Mismatch." + target));

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }

    [Test]
    [Description("A missing, unresolved, non-method or identical target is refused with the matching code")]
    [TestCase(null, FailureCode.InvalidArgument)]
    [TestCase("M:Inv.Lib.New.Missing", FailureCode.NotFound)]
    [TestCase("T:Inv.Lib.New", FailureCode.InvalidArgument)]
    [TestCase(OldAdd, FailureCode.InvalidArgument)]
    public async Task ReplaceInvocation_BadTargetId_IsRefused(string? target, string expectedCode)
    {
        await SeedInvocationAsync(CallersFile());

        var error = await ServiceError.ExpectAsync(() => RunInvocationAsync(SemanticReplaceMode.apply, OldAdd, target));

        Assert.That(error.ErrorCode, Is.EqualTo(expectedCode));
        AssertNothingApplied();
    }

    private const string RecursionPath = "ContosoOrders.Core/Inv/Recursion.cs";

    private const string RecursionSource = """
        namespace Inv.Rec;

        public static class Old
        {
            public static void Log(int value) { }
        }

        public static class New
        {
            public static void Log(int value)
            {
                Old.Log(value);
            }

            public static void Helper()
            {
                Old.Log(1);
            }
        }

        public class User
        {
            public void Call()
            {
                Old.Log(2);
            }
        }
        """;

    [Test]
    [Description("A call in a sibling of the target method is rewritten, flagged and given a TODO; the call in the target method is skipped; an outside call gets no TODO")]
    public async Task ReplaceInvocation_InsideTargetType_FlagsAndCommentsRewrittenSitesOnly()
    {
        await SeedInMemoryAsync((RecursionPath, RecursionSource));

        var data = Data(await RunInvocationAsync(SemanticReplaceMode.apply, "M:Inv.Rec.Old.Log(System.Int32)", "M:Inv.Rec.New.Log(System.Int32)"));

        Assert.That(FindSite(data, "Recursion.cs", "Old.Log(1)").GetProperty("RecursionReview").GetBoolean(), Is.True);
        Assert.That(FindSite(data, "Recursion.cs", "Old.Log(2)").TryGetProperty("RecursionReview", out _), Is.False);
        Assert.That(FindSite(data, "Recursion.cs", "Old.Log(value)").GetProperty("UnsupportedReason").ValueKind, Is.EqualTo(JsonValueKind.String));

        var text = ReadSeeded(RecursionPath);
        var lines = text.Split('\n').Select(line => line.Trim()).ToList();
        Assert.That(lines.Count(line => line.StartsWith("// TODO:", StringComparison.Ordinal)), Is.EqualTo(1));
        Assert.That(lines[lines.IndexOf("New.Log(1);") - 1], Does.StartWith("// TODO:"));
        Assert.That(lines, Does.Contain("New.Log(2);"));
        Assert.That(lines, Does.Contain("Old.Log(value);"));
        static int BareLineFeeds(string value) => System.Text.RegularExpressions.Regex.Count(value, "(?<!\r)\n");
        Assert.That(BareLineFeeds(text), Is.EqualTo(BareLineFeeds(RecursionSource)), "The inserted line uses the file's line ending");
    }

    private const string ReturnsPath = "ContosoOrders.Core/Inv/Returns.cs";

    private const string ReturnsSource = """
        namespace Inv.Ret;

        public static class Old
        {
            public static int Count() => 0;
            public static T Echo<T>(T value) => value;
        }

        public static class New
        {
            public static string Count() => "";
            public static T Echo<T>(T value) where T : class => value;
        }

        public class User
        {
            public void Statement() { Old.Count(); }
            public void Boxed() { object o = Old.Count(); }
            public void Typed() { int n = Old.Count(); }
            public void Inferred() { var v = Old.Count(); }
            public void Reference() { Old.Echo("a"); }
            public void Value() { Old.Echo(1); }
        }
        """;

    [Test]
    [Description("A return type or stricter constraint difference refuses, writes nothing and lists the calls in two groups")]
    [TestCase("M:Inv.Ret.Old.Count", "M:Inv.Ret.New.Count", new[] { "Old.Count()", "Old.Count()" }, new[] { "Old.Count()", "Old.Count()" })]
    [TestCase("M:Inv.Ret.Old.Echo``1(``0)", "M:Inv.Ret.New.Echo``1(``0)", new[] { "Old.Echo(\"a\")" }, new[] { "Old.Echo(1)" })]
    public async Task ReplaceInvocation_ReturnOrConstraintDiffers_RefusesWithGroupedSites(string source, string target, string[] compatible, string[] incompatible)
    {
        await SeedInMemoryAsync((ReturnsPath, ReturnsSource));

        var error = await ServiceError.ExpectAsync(() => RunInvocationAsync(SemanticReplaceMode.apply, source, target));

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        var rows = error.StructuredDetail!.Cast<SemanticReplaceSite>().ToList();
        Assert.That(rows.Where(row => row.UnsupportedReason is null).Select(row => row.Before), Is.EqualTo(compatible));
        Assert.That(rows.Where(row => row.UnsupportedReason is not null).Select(row => row.Before), Is.EqualTo(incompatible));
        var wire = JsonSerializer.SerializeToElement(error);
        Assert.That(wire.GetProperty("StructuredDetail")[0].GetProperty("Before").GetString(), Is.EqualTo(rows[0].Before));
        Assert.That(ReadSeeded(ReturnsPath), Is.EqualTo(ReturnsSource));
        AssertNothingApplied();
    }
}
