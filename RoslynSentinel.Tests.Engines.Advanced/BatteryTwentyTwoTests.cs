// Battery #22 engine tests (split from the tool-level battery in Tests.Tools.Advanced).
using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.Data;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Analysis;
using RoslynSentinel.Engines.Basic.ProjectStructure;
using RoslynSentinel.Engines.Basic.Queries;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tests.Fakes;

#pragma warning disable CS8618
namespace RoslynSentinel.Tests.Engines.Advanced;

[TestFixture]
public class BatteryTwentyTwoTests
{
    private IWorkspaceManager _workspaceManager;
    private SentinelConfiguration _config;
    private MetricsEngine _metricsEngine;
    private DeadCodeEngine _deadCodeEngine;
    private DocumentationEngine _documentationEngine;
    private SolutionStructureEngine _solutionStructureEngine;
    private SymbolNavigationEngine _symbolNavigationEngine;
    private DependencyInjectionEngine _dependencyInjectionEngine;
    private DiscoveryEngine _discoveryEngine;
    private static readonly string RichSource = Sources.RichOrderService;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _config = Support.Basic.TestEngines.SentinelConfiguration();
        _metricsEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.MetricsEngine(_workspaceManager);
        _deadCodeEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.DeadCodeEngine(_workspaceManager, _config);
        _documentationEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.DocumentationEngine(_workspaceManager);
        _solutionStructureEngine = Support.Basic.TestEngines.SolutionStructureEngine(_workspaceManager, _config);
        _antiPatternEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.AntiPatternEngine(_workspaceManager, _config);
        _symbolNavigationEngine = Support.Basic.TestEngines.SymbolNavigationEngine(_workspaceManager, NullLogger<SymbolNavigationEngine>.Instance);
        _dependencyInjectionEngine = RoslynSentinel.Tests.Support.Advanced.TestEnginesAdvanced.DependencyInjectionEngine(_workspaceManager);
        _discoveryEngine = Support.Basic.TestEngines.DiscoveryEngine(_workspaceManager, _symbolNavigationEngine);

        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [("Wrappers.cs", RichSource)]);
        _workspaceManager.SetTestSolution(solution);
    }

    [TearDown]
    public void TearDown() => _workspaceManager?.Dispose();
    private void SetSource(string source, string fileName = "Test.cs")
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(fileName, source)]);
        _workspaceManager.SetTestSolution(solution);
    }

    // --- FindUnusedPrivateMembers (via DeadCodeEngine) ---
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task FindUnusedPrivateMembers_ValidClass_ReturnsList()
    {
        SetSource("public class Order\n{\n    private void Unused() { }\n    public int Id { get; set; }\n}", "Test.cs");
        var result = await _deadCodeEngine.FindUnusedPrivateMembersAsync("Test.cs", "Order");
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result.Single().SymbolName, Is.EqualTo("Unused"));
        Assert.That(result.Single().Type, Is.EqualTo("UnusedPrivateMember"));
        // Fields are covered by DetectUnusedPrivateFieldsAsync (see DetectUnusedPrivateFields_ValidFile_ReturnsList); FindUnusedPrivateMembers covers methods and properties by design
    }

    // --- DetectUnusedPrivateFields (via DeadCodeEngine) ---
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task DetectUnusedPrivateFields_ValidFile_ReturnsList()
    {
        SetSource("public class Order\n{\n    private int _unused;\n}", "Test.cs");
        var result = await _deadCodeEngine.DetectUnusedPrivateFieldsAsync("Test.cs");
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result.Single().SymbolName, Is.EqualTo("_unused"));
    }

    // --- DetectUnusedLocalVariables (via DeadCodeEngine) ---
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task DetectUnusedLocalVariables_ValidFile_ReturnsList()
    {
        SetSource("public class Order\n{\n    public void M()\n    {\n        var unusedLocal = 1;\n    }\n}", "Test.cs");
        var result = await _deadCodeEngine.DetectUnusedLocalVariablesAsync("Test.cs");
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result.Single().SymbolName, Is.EqualTo("unusedLocal"));
    }

    // --- FindUninstantiatedTypes (via AnalysisEngine) ---
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task FindUninstantiatedTypes_ValidSolution_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _deadCodeEngine.FindUninstantiatedTypesAsync();
        Assert.That(result, Has.Count.EqualTo(2));
        Assert.That(result, Does.Contain("Type 'TestProj.Order' in Test.cs is never instantiated."));
        Assert.That(result, Does.Contain("Type 'TestProj.OrderService' in Test.cs is never instantiated."));
        //Assert.That(result.Count > 0);
    }

    // --- FindCircularDependencies (no params, via AnalysisEngine) ---
    [Test]
    [Category("SolutionStructureEngine")] // sentinel:auto-category
    public async Task FindCircularDependencies_NoParams_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _solutionStructureEngine.FindCircularDependenciesAsync();
        Assert.That(result, Is.Empty);
        // the engine detects type-level cycles, not project-reference cycles (see FindCircularDependencies_TypeCycle_ReportsBothTypes)
    }

    [Test]
    [Category("SolutionStructureEngine")] // sentinel:auto-category
    public async Task FindCircularDependencies_TypeCycle_ReportsBothTypes()
    {
        var source = """
            namespace TestProj;

            public class A
            {
                public B? Partner { get; set; }
            }

            public class B
            {
                public A? Partner { get; set; }
            }
            """;
        SetSource(source, "Cycle.cs");
        var result = await _solutionStructureEngine.FindCircularDependenciesAsync();
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result[0].Cycle, Is.EqualTo(new[] { "TestProj.A", "TestProj.B", "TestProj.A" }));
        Assert.That(result[0].CycleType, Is.EqualTo("Direct"));
    }

    // --- DocumentPocoFields (via DocumentationEngine) ---
    [Test]
    [Category("DocumentationEngine")] // sentinel:auto-category
    public async Task DocumentPocoFields_ValidClass_ReturnsString()
    {
        SetSource("public class Order\n{\n    public int OrderId { get; set; }\n}", "Test.cs");
        var result = await _documentationEngine.DocumentPocoFieldsAsync("Test.cs", "Order");
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("[Description(\"Gets or sets the OrderId.\")]"));
    }

    [Test]
    [Category("DocumentationEngine")] // sentinel:auto-category
    public async Task DocumentPocoFields_PublicFields_AnnotatedWithGetsOrSetsOrGets()
    {
        const string code = @"
public class Model {
    public int Count;
    public readonly string Name = ""x"";
    public int Total { get; set; }
}";
        SetSource(code, "Test.cs");
        var result = await _documentationEngine.DocumentPocoFieldsAsync("Test.cs", "Model");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("[Description(\"Gets or sets the Count.\")]"));
        Assert.That(result.UpdatedText, Does.Contain("[Description(\"Gets the Name.\")]"));
        Assert.That(result.UpdatedText, Does.Contain("[Description(\"Gets or sets the Total.\")]"));
    }

    [Test]
    [Category("DocumentationEngine")] // sentinel:auto-category
    public async Task DocumentPocoFields_NonPublicConstStaticAndMultiVariableFields_AreSkipped()
    {
        const string code = @"
public class Model {
    private int hidden;
    public const int Max = 1;
    public static int Shared;
    public int a, b;
    public int P { get; set; }
}";
        SetSource(code, "Test.cs");
        var result = await _documentationEngine.DocumentPocoFieldsAsync("Test.cs", "Model");
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText.Split("[Description(").Length - 1, Is.EqualTo(1), "Only the property P may be annotated");
        Assert.That(result.UpdatedText, Does.Contain("[Description(\"Gets or sets the P.\")]"));
    }

    [Test]
    [Category("DocumentationEngine")] // sentinel:auto-category
    public async Task DocumentPocoFields_RunTwiceWithFields_SecondRunIsAlreadyInTargetState()
    {
        const string code = @"
public class Model {
    public int Count;
    public readonly string Name = ""x"";
}";
        SetSource(code, "Test.cs");
        var first = await _documentationEngine.DocumentPocoFieldsAsync("Test.cs", "Model");
        SetSource(first.UpdatedText, "Test.cs");
        var second = await _documentationEngine.DocumentPocoFieldsAsync("Test.cs", "Model");
        Assert.That(second.Outcome, Is.EqualTo(EditOutcome.AlreadyInTargetState));
        Assert.That(second.UpdatedText, Is.EqualTo(first.UpdatedText));
    }

    // --- GenerateEqualityOverrides (via AnalysisEngine) ---
    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task GenerateEqualityOverrides_ValidClass_ReturnsString()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _antiPatternEngine.GenerateEqualityOverridesAsync("Test.cs", "Order");
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Outcome, Is.EqualTo(EditOutcome.Modified));
        Assert.That(result.UpdatedText, Does.Contain("GetHashCode"));
    }

    // --- FindUnusedReferences (via DependencyEngine) ---
    [Test]
    [Category("DependencyEngine")] // sentinel:auto-category
    public async Task FindUnusedReferences_ValidProject_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _solutionStructureEngine.FindUnusedReferencesAsync("TestProj");
        Assert.That(result, Is.Empty);
    }

    [Test]
    [Category("DependencyEngine")] // sentinel:auto-category
    public async Task FindUnusedReferences_UnreferencedProjectReference_IsReported()
    {
        var projectIdA = ProjectId.CreateNewId();
        var projectIdB = ProjectId.CreateNewId();
        var solution = new AdhocWorkspace().CurrentSolution
            .AddProject(projectIdA, "ProjA", "ProjA", LanguageNames.CSharp)
            .AddProject(projectIdB, "ProjB", "ProjB", LanguageNames.CSharp)
            .AddProjectReference(projectIdA, new ProjectReference(projectIdB));
        _workspaceManager.SetTestSolution(solution);
        var result = await _solutionStructureEngine.FindUnusedReferencesAsync("ProjA");
        Assert.That(result, Is.EqualTo(new[] { "ProjB" }));
    }

    // A fake over real .csproj files: the package check reads only each project's name and FilePath.
    private static FakeWorkspaceManager CreateWorkspaceOverProjectFiles(IEnumerable<string> csprojPaths)
    {
        var solution = new AdhocWorkspace().CurrentSolution;
        foreach (var path in csprojPaths)
        {
            var name = Path.GetFileNameWithoutExtension(path);
            solution = solution.AddProject(ProjectInfo.Create(ProjectId.CreateNewId(name), VersionStamp.Create(), name, name, LanguageNames.CSharp, filePath: path));
        }

        var manager = FakeWorkspaceManager.ReadWrite();
        manager.SetTestSolution(solution);
        return manager;
    }

    // --- CheckPackageInconsistency (via DependencyEngine) ---
    // Reads each project.FilePath off disk (regexes <PackageReference> out of the raw .csproj XML ->
    // Roslyn's in-memory Project model has no NuGet-version API), so unlike the rest of this battery the
    // projects must point at real .csproj files (a TestSolutionFixture copy); no MSBuild load is needed.
    [Test]
    [Category("DependencyEngine")] // sentinel:auto-category
    public async Task CheckPackageInconsistency_ValidSolution_ReturnsList()
    {
        using var fixture = new TestSolutionFixture();
        var csprojPaths = Directory.EnumerateFiles(fixture.SolutionDirectory, "*.csproj", SearchOption.AllDirectories).ToArray();
        Assert.That(csprojPaths, Has.Length.GreaterThanOrEqualTo(2), "an empty result must come from projects that were really read");
        using var workspaceManager = CreateWorkspaceOverProjectFiles(csprojPaths);
        var solutionStructureEngine = Support.Basic.TestTools.Create<SolutionStructureEngine>(workspaceManager);
        var result = await solutionStructureEngine.CheckPackageInconsistencyAsync();
        Assert.That(result, Is.Empty);
    }

    [Test]
    [Category("DependencyEngine")] // sentinel:auto-category
    public async Task CheckPackageInconsistency_MismatchedVersions_IsReported()
    {
        using var fixture = new TestSolutionFixture();
        var csprojPaths = Directory.EnumerateFiles(fixture.SolutionDirectory, "*.csproj", SearchOption.AllDirectories).Order().ToArray();
        Assert.That(csprojPaths, Has.Length.GreaterThanOrEqualTo(2));
        const string packageId = "Contoso.Fixture.Probe";
        var firstText = await File.ReadAllTextAsync(csprojPaths[0]);
        await File.WriteAllTextAsync(csprojPaths[0], firstText.Replace("</Project>", $"  <ItemGroup>\n    <PackageReference Include=\"{packageId}\" Version=\"13.0.1\" />\n  </ItemGroup>\n</Project>"));
        var secondText = await File.ReadAllTextAsync(csprojPaths[1]);
        await File.WriteAllTextAsync(csprojPaths[1], secondText.Replace("</Project>", $"  <ItemGroup>\n    <PackageReference Include=\"{packageId}\" Version=\"12.0.3\" />\n  </ItemGroup>\n</Project>"));
        using var workspaceManager = CreateWorkspaceOverProjectFiles(csprojPaths);
        var solutionStructureEngine = Support.Basic.TestTools.Create<SolutionStructureEngine>(workspaceManager);
        var result = await solutionStructureEngine.CheckPackageInconsistencyAsync();
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result[0], Does.StartWith($"Package '{packageId}' has multiple versions: "));
        Assert.That(result[0], Does.Contain($"{Path.GetFileNameWithoutExtension(csprojPaths[0])} (13.0.1)"));
        Assert.That(result[0], Does.Contain($"{Path.GetFileNameWithoutExtension(csprojPaths[1])} (12.0.3)"));
    }

    // --- FindUnusedInterfaces (via AnalysisEngine) ---
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task FindUnusedInterfaces_ValidSolution_ReturnsList()
    {
        SetSource("namespace TestProj;\npublic interface IFoo { }\npublic class Bar { }", "Test.cs");
        var result = await _deadCodeEngine.FindUnusedInterfacesAsync();
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result, Does.Contain("Interface 'IFoo' has no implementations."));
        //Assert.That(result.Count > 0);
    }

    // --- FindInternalClassesThatCouldBePrivate (via AnalysisEngine) ---
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task FindInternalClassesThatCouldBePrivate_ValidSolution_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _deadCodeEngine.FindInternalClassesThatCouldBePrivateAsync();
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.Count > 0);
    }

    // --- FindLargeSwitchStatements (via AnalysisEngine) ---
    [Test]
    [Category("AntiPatternEngine")] // sentinel:auto-category
    public async Task FindLargeSwitchStatements_ValidSolution_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _antiPatternEngine.FindLargeSwitchStatementsAsync();
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.Count > 0);
    }

    // --- FindStructuralSmells (via SolutionStructureEngine) ---
    [Test]
    [Category("SolutionStructureEngine")] // sentinel:auto-category
    public async Task FindStructuralSmells_ValidSolution_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _solutionStructureEngine.FindStructuralSmellsAsync();
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Count > 0);
    }

    // --- FindUnusedConstructors (via DeadCodeEngine) ---
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task FindUnusedConstructors_ValidFile_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _deadCodeEngine.FindUnusedConstructorsAsync("Test.cs");
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.Count > 0);
    }

    // --- CheckForUnusedEventSubscriptions (via DeadCodeEngine) ---
    [Test]
    [Category("DeadCodeEngine")] // sentinel:auto-category
    public async Task CheckForUnusedEventSubscriptions_ValidFile_ReturnsList()
    {
        SetSource("public class Publisher\n{\n    public event System.EventHandler Changed;\n}\npublic class Listener\n{\n    public Listener(Publisher p)\n    {\n        p.Changed += OnChanged;\n    }\n    private void OnChanged(object s, System.EventArgs e) { }\n}", "Test.cs");
        var result = await _deadCodeEngine.CheckForUnusedEventSubscriptionsAsync("Test.cs");
        Assert.That(result, Has.Count.EqualTo(1));
        Assert.That(result.Single().SymbolName, Is.EqualTo("p.Changed"));
        //Assert.That(result, Is.Not.Null);
    }

    // --- FindReadonlyFieldCandidates (via SymbolNavigationEngine) ---
    [Test]
    [Category("SymbolNavigationEngine")] // sentinel:auto-category
    public async Task FindReadonlyFieldCandidates_ValidFile_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _symbolNavigationEngine.FindReadonlyFieldCandidatesAsync("Test.cs");
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.Count > 0);
    }

    // --- AnalyzeTypeCohesion (via MetricsEngine) ---
    [Test]
    [Category("MetricsEngine")] // sentinel:auto-category
    public async Task AnalyzeTypeCohesion_ValidFile_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _metricsEngine.AnalyzeTypeCohesionAsync("Test.cs");
        Assert.That(result, Is.Not.Null);
        Assert.That(result.Count > 0);
    }

    // --- FindCircularDependencies (with projectName, via SolutionStructureEngine) ---
    [Test]
    [Category("SolutionStructureEngine")] // sentinel:auto-category
    public async Task FindCircularDependencies_WithProjectName_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _solutionStructureEngine.FindCircularDependenciesAsync("TestProj");
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.Count > 0);
    }

    // --- FindAllThrowSites (via DiscoveryEngine) ---
    [Test]
    [Category("DiscoveryEngine")] // sentinel:auto-category
    public async Task FindAllThrowSites_ValidSolution_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _discoveryEngine.FindAllThrowSitesAsync();
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.Count > 0);
    }

    // --- FindServicesNotRegistered (via DependencyInjectionEngine) ---
    [Test]
    [Category("DependencyInjectionEngine")] // sentinel:auto-category
    public async Task FindServicesNotRegistered_ValidSolution_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _dependencyInjectionEngine.FindServicesNotRegisteredAsync();
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.Count > 0);
    }

    // --- FindTodoFixmeComments (via DiscoveryEngine) ---
    [Test]
    [Category("DiscoveryEngine")] // sentinel:auto-category
    public async Task FindTodoFixmeComments_ValidSolution_ReturnsList()
    {
        SetSource(RichSource, "Test.cs");
        var result = await _discoveryEngine.FindTodoFixmeCommentsAsync();
        Assert.That(result, Is.Not.Null);
        //Assert.That(result.Count > 0);
    }

    public AntiPatternEngine _antiPatternEngine;
}