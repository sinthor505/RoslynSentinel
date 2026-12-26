using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Tests.Ratchets;

// Ratchet for test use of the real PersistentWorkspaceManager (plan_test_workspace_fake_migration_remainder). Tests use
// FakeWorkspaceManager; a file that needs the real manager is listed below with a reason, and the list only shrinks.
//
// Counted in every test and test-support project (syntax nodes only, so comments and string literals never match):
//   - new PersistentWorkspaceManager(...), also target-typed new() in a PersistentWorkspaceManager declaration
//   - TestEngines.PersistentWorkspaceManager(...)
//   - AddPersistentWorkspace(...) and BuildWithRealWorkspace(...)
//   - PersistentWorkspaceManager as the type argument of GetService/GetRequiredService/AddSingleton/CreateInstance etc.
//   - CreateProvider() or CreateProvider(null) of TestEngines/TestEnginesAdvanced
//   - AddRoslynSentinelEngines*() in a method with no unconditional AddWorkspaceRoles(...) (the real one stays registered)
//   - ModelEvalMcpEnvironment.CreateAsync(...) without "loadSolution: false"
//   - ModelEvalFakeModelEnvironment.CreateAsync(...) with a withFixture argument other than false
//
// Not detectable from text (not covered):
//   - CreateProvider(manager) where the variable is null at run time
//   - a new helper that wraps one of these: only the helper's own file is reported, not its callers
//   - using aliases, reflection, or a manager registered by a production method other than AddRoslynSentinelEngines*
//     and AddPersistentWorkspace
//   - the registration and CreateProvider kinds report that the real manager is registered, not that it is ever resolved
[TestFixture]
[Category("RealWorkspaceManagerRatchet")]
[Category("Ratchet")]
public class RealWorkspaceManagerRatchetTests
{
    private const string ManagerName = "PersistentWorkspaceManager";

    private static readonly HashSet<string> DiMethodNames = new(StringComparer.Ordinal)
    {
        "GetService", "GetRequiredService", "AddSingleton", "AddScoped", "AddTransient", "CreateInstance",
    };

    private static string? SimpleName(ExpressionSyntax? expression) => expression switch
    {
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
        MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText,
        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
        SimpleNameSyntax simple => simple.Identifier.ValueText,
        _ => null,
    };

    private static string? ReceiverName(InvocationExpressionSyntax invocation) =>
        invocation.Expression is MemberAccessExpressionSyntax access ? SimpleName(access.Expression) : null;

    private static bool IsTargetTypedManager(ImplicitObjectCreationExpressionSyntax creation) => creation.Parent switch
    {
        EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax declaration } }
            => SimpleName(declaration.Type) == ManagerName,
        ArrowExpressionClauseSyntax { Parent: MethodDeclarationSyntax method } => SimpleName(method.ReturnType) == ManagerName,
        _ => false,
    };

    // True when the enclosing method (or local function) replaces the workspace roles on every path.
    private static bool ReplacesWorkspaceRoles(InvocationExpressionSyntax registration)
    {
        var body = registration.Ancestors().FirstOrDefault(a => a is BaseMethodDeclarationSyntax or LocalFunctionStatementSyntax);
        return body is not null && body.DescendantNodes().OfType<InvocationExpressionSyntax>().Any(call =>
            SimpleName(call.Expression) == "AddWorkspaceRoles"
            && !call.Ancestors().TakeWhile(a => a != body).Any(a => a is IfStatementSyntax));
    }

    private static string? InvocationKind(InvocationExpressionSyntax invocation)
    {
        var name = SimpleName(invocation.Expression);
        var receiver = ReceiverName(invocation);
        var arguments = invocation.ArgumentList.Arguments;

        var genericName = invocation.Expression switch
        {
            MemberAccessExpressionSyntax { Name: GenericNameSyntax generic } => generic,
            GenericNameSyntax generic => generic,
            _ => null,
        };
        if (genericName is not null && DiMethodNames.Contains(genericName.Identifier.ValueText)
            && genericName.TypeArgumentList.Arguments.Any(type => SimpleName(type) == ManagerName))
        {
            return "DI " + genericName.Identifier.ValueText;
        }

        switch (name)
        {
            case ManagerName when receiver == "TestEngines":
                return "TestEngines factory";
            case "AddPersistentWorkspace" or "BuildWithRealWorkspace":
                return name;
            case "CreateProvider" when receiver is null or "TestEngines" or "TestEnginesAdvanced"
                && (arguments.Count == 0 || arguments.Count == 1 && arguments[0].Expression.IsKind(SyntaxKind.NullLiteralExpression)):
                return "CreateProvider()";
            case "CreateAsync" when receiver == "ModelEvalMcpEnvironment"
                && !arguments.Any(a => a.NameColon?.Name.Identifier.ValueText == "loadSolution" && a.Expression.IsKind(SyntaxKind.FalseLiteralExpression)):
                return "ModelEvalMcpEnvironment real load";
            case "CreateAsync" when receiver == "ModelEvalFakeModelEnvironment"
                && arguments.Any(a => a.NameColon?.Name.Identifier.ValueText == "withFixture" && !a.Expression.IsKind(SyntaxKind.FalseLiteralExpression)):
                return "ModelEvalFakeModelEnvironment withFixture";
        }

        return name is not null && name.StartsWith("AddRoslynSentinelEngines", StringComparison.Ordinal) && !ReplacesWorkspaceRoles(invocation)
            ? "engine registration without AddWorkspaceRoles"
            : null;
    }

    private static List<string> FindRealManagerUses(SyntaxNode root)
    {
        var kinds = new List<string>();
        foreach (var node in root.DescendantNodes())
        {
            var kind = node switch
            {
                ObjectCreationExpressionSyntax creation when SimpleName(creation.Type) == ManagerName => "new " + ManagerName,
                ImplicitObjectCreationExpressionSyntax implicitCreation when IsTargetTypedManager(implicitCreation) => "new " + ManagerName,
                InvocationExpressionSyntax invocation => InvocationKind(invocation),
                _ => null,
            };

            if (kind is not null)
            {
                kinds.Add(kind);
            }
        }

        return kinds;
    }

    // Relative path to the distinct kinds found, over every test and test-support project, skipping bin, obj and Worktree.
    private static SortedDictionary<string, string> MeasureUsers()
    {
        var repo = RepoRootLocator.Find(AppContext.BaseDirectory);
        var users = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var scanned = 0;
        foreach (var projectDir in Directory.GetDirectories(repo, "RoslynSentinel.*"))
        {
            if (!Path.GetFileName(projectDir).Contains("Tests", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(projectDir, "*.cs", SearchOption.AllDirectories))
            {
                var relativePath = Path.GetRelativePath(repo, file).Replace('\\', '/');
                if (relativePath.Split('/').Any(segment => segment is "bin" or "obj" or "Worktree"))
                {
                    continue;
                }

                scanned++;
                var kinds = FindRealManagerUses(CSharpSyntaxTree.ParseText(File.ReadAllText(file), path: file).GetRoot());
                if (kinds.Count > 0)
                {
                    users[relativePath] = string.Join(", ", kinds.Distinct());
                }
            }
        }

        Assert.That(scanned, Is.GreaterThan(0), "The scan found no test .cs files; the repo root lookup is broken.");
        return users;
    }

    // Files that may use the real manager, grouped by reason. Only shrinks.
    private static readonly (string Reason, string[] Files)[] AllowedGroups =
    [
        ("MSBuild load/restore/reload, or the manager's own load and solution state",
        [
            "RoslynSentinel.Tests.Common/AnalyzerRuleStoreWorkspaceLoadTests.cs",
            "RoslynSentinel.Tests/EditEffectSolutionSwitchTests.cs",
            "RoslynSentinel.Tests/LargeResultLoadSweepTests.cs",
            "RoslynSentinel.Tests.Services.Basic/LoadSolutionForceReloadRestoreIntegrationTests.cs",
            "RoslynSentinel.Tests.Services.Basic/LoadSolutionForceReloadRestoreTests.cs",
            "RoslynSentinel.Tests.Services.Basic/LoadSolutionHandWrittenCsprojRestoreIntegrationTests.cs",
            "RoslynSentinel.Tests.Services.Basic/LoadSolutionWaitTests.cs",
            "RoslynSentinel.Tests.Services.Advanced/UnrestoredAdvancedWriteRefusalTests.cs",
            "RoslynSentinel.Tests.Services.Basic/UnrestoredWriteRefusalTests.cs",
            "RoslynSentinel.Tests/SolutionLoadStatusTests.cs",
            "RoslynSentinel.Tests.Server/WorkspaceBrokenProjectReloadTests.cs",
            "RoslynSentinel.Tests.Server/WorkspaceReloadFailureStatusTests.cs",
            "RoslynSentinel.Tests.Server/PostStartupActionsTests.cs",
            "RoslynSentinel.Tests.Server/SolutionNotLoadedHintWireTests.cs",
            "RoslynSentinel.Tests.Server/ServiceHintRenderingTests.cs",
            "RoslynSentinel.Tests/LoadSolutionPathSanitizationTests.cs",
            "RoslynSentinel.Tests/TestSolutionFixtureRestoreTests.cs",
            "RoslynSentinel.Tests/WorkspaceRefreshTests.cs",
            "RoslynSentinel.Tests/WorkspaceReloadFailureTests.cs",
            "RoslynSentinel.Tests/WorkspaceLockDisciplineTests.cs",
            "RoslynSentinel.Tests/WorkspaceReloadTrackingTests.cs",
            "RoslynSentinel.Tests/WorkspaceWarmupWiringTests.cs",
        ]),
        ("File watcher, drift, fold or stale-read against disk",
        [
            "RoslynSentinel.Tests.Services.Advanced/StaleReadCommentingTests.cs",
            "RoslynSentinel.Tests.Services.Advanced/BulkCommentHostCheckTests.cs",
            "RoslynSentinel.Tests.Engines.Advanced/StaleReadCodeAugmentEngineTests.cs",
            "RoslynSentinel.Tests.Services.Advanced/StaleReadAsyncifyTests.cs",
            "RoslynSentinel.Tests.Asyncify/StaleReadBatchEngineTests.cs",
"RoslynSentinel.Tests.Common/FoldOnReadTests.cs",
"RoslynSentinel.Tests.Common/FoldPendingGuardTests.cs",
"RoslynSentinel.Tests.Common/StaleReadGuardTests.cs",
"RoslynSentinel.Tests.Common/StaleReadLedgerRefreshTests.cs",
"RoslynSentinel.Tests.Common/WorkspaceWatcherFoldTests.cs",
            "RoslynSentinel.Tests.Services.Basic/CreateProjectOwnWritesTests.cs",
            "RoslynSentinel.Tests.Services.Basic/FoldOnReadToolTests.cs",
            "RoslynSentinel.Tests/DebounceFoldWriteLockTests.cs",
            "RoslynSentinel.Tests/PersistentWorkspaceManagerLinkedFileTests.cs",
            "RoslynSentinel.Tests.Services.Basic/FoldOnReadServiceForwardingTests.cs",
            "RoslynSentinel.Tests.Services.Basic/StaleReadEngineToolsTests.cs",
            "RoslynSentinel.Tests.Services.Basic/StaleReadWriteToolsTests.cs",
            "RoslynSentinel.Tests.Services.Basic/CompileRefusalRetryTests.cs",
            "RoslynSentinel.Tests/WorkspaceBuildConfigAndFoldTests.cs",
            "RoslynSentinel.Tests/WorkspaceDebounceReloadTests.cs",
            "RoslynSentinel.Tests.Services.Basic/WriteFailureToolTests.cs",
        ]),
        ("Behaviour inside the real write chokepoint: locks, lease, rollback, attribution, effects, ledger, halt, stale refusal",
        [
"RoslynSentinel.Tests.Common/ApplyDeleteValidationTests.cs",
"RoslynSentinel.Tests.Common/ApplyPostImagesTests.cs",
"RoslynSentinel.Tests.Common/CrossProcessWriteLockChokepointTests.cs",
"RoslynSentinel.Tests.Common/EdgeGateLeaseTests.cs",
"RoslynSentinel.Tests.Common/EditAttributionConflictRefusalTests.cs",
"RoslynSentinel.Tests.Common/EditAttributionRecordingTests.cs",
"RoslynSentinel.Tests.Common/EditAttributionRevalidationTests.cs",
"RoslynSentinel.Tests.Common/EditEffectChokepointTests.cs",
"RoslynSentinel.Tests.Common/WriteChokepointGuardOrderTests.cs",
            "RoslynSentinel.Tests.Battery.Basic/ScopedLedgerOperatingModeTests.cs",
            "RoslynSentinel.Tests.Battery.Basic/ScopedOperationLedgerBlockingTests.cs",
            "RoslynSentinel.Tests.Battery.Basic/ScopedOperationLedgerRefusalTests.cs",
            "RoslynSentinel.Tests.Services.Basic/ScopedOperationLedgerReleaseTests.cs",
            "RoslynSentinel.Tests.Battery.Basic/UnrecoverableBreakerTests.cs",
            "RoslynSentinel.Tests.Services.Basic/BatteryTwentyTests.cs",
            "RoslynSentinel.Tests.Services.Basic/EditEffectEmitterTests.cs",
            "RoslynSentinel.Tests.Services.Basic/EditEffectSliceFourTests.cs",
            "RoslynSentinel.Tests.Services.Basic/UndoChangeConcurrentEditTests.cs",
            "RoslynSentinel.Tests/WorkspaceStaleRefusalTests.cs",
        ]),
        ("Disk state is the output: EOL/BOM bytes, undo, file moves, non-project files",
        [
"RoslynSentinel.Tests.Common/EolChokepointConversionTests.cs",
"RoslynSentinel.Tests.Engines.Basic/MoveAllTypesToFilesTests.cs",
"RoslynSentinel.Tests.Engines.Basic/WriteChokepointGuardrailTests.cs",
            "RoslynSentinel.Tests.Services.Basic/ChangeNamespaceToolTests.cs",
            "RoslynSentinel.Tests.Services.Basic/CreateFileDeleteFileTests.cs",
            "RoslynSentinel.Tests.Services.Basic/EolInheritanceTests.cs",
            "RoslynSentinel.Tests.Services.Basic/ExtractMethodEolEndToEndTests.cs",
            "RoslynSentinel.Tests.Services.Basic/MemberAddManyUndoTests.cs",
            "RoslynSentinel.Tests.Services.Basic/MoveFileCopyAndObsoleteTests.cs",
            "RoslynSentinel.Tests.Services.Basic/MoveFileProjectEdgeTests.cs",
            "RoslynSentinel.Tests.Services.Basic/MoveFileSetTests.cs",
            "RoslynSentinel.Tests.Services.Basic/MoveFileTests.cs",
            "RoslynSentinel.Tests.Services.Basic/PathCaseLookupRegressionTests.cs",
            "RoslynSentinel.Tests.Services.Basic/RenameSymbolRenamesFileTests.cs",
            "RoslynSentinel.Tests.Services.Basic/ReplaceRangeTests.cs",
            "RoslynSentinel.Tests.Services.Basic/ReplaceSnippetNonProjectFileTests.cs",
            "RoslynSentinel.Tests.Services.Basic/SemanticFindReplaceConstructionTests.cs",
            "RoslynSentinel.Tests.Services.Basic/SemanticFindReplaceNullForgivingTests.cs",
            "RoslynSentinel.Tests.Services.Basic/UndoChangeCreatedAndValidationTests.cs",
            "RoslynSentinel.Tests.Services.Basic/UndoChangeTests.cs",
            "RoslynSentinel.Tests/DiskWriteRoundTripTests.cs",
        ]),
        ("Real disk-write failure (read-only file) or blob contents",
        [
            "RoslynSentinel.Tests.Asyncify/AsyncBatchEngineFlagOutcomeTests.cs",
            "RoslynSentinel.Tests.Services.Advanced/SentinelAsyncifyToolsTests.cs",
        ]),
        ("The manager, fake/real parity or the production DI wiring is the subject",
        [
"RoslynSentinel.Tests.Engines.Advanced/BugFixTests.cs",
"RoslynSentinel.Tests.Common/WorkspaceResolveEolTests.cs",
            "RoslynSentinel.Tests.Battery.Basic/OrientationBreakerTests.cs",
            "RoslynSentinel.Tests.Server/DependencyInjectionTests.cs",
            "RoslynSentinel.Tests.Server/PersistentWorkspaceRegistrationTests.cs",
            "RoslynSentinel.Tests.Server/ServerStatusRoleInjectionTests.cs",
            "RoslynSentinel.Tests.Tools.Advanced/RoleInjectionAdvancedTests.cs",
            "RoslynSentinel.Tests.Tools.Advanced/ToolClassRegistrationAdvancedTests.cs",
            "RoslynSentinel.Tests.Tools.Basic/RoleInjectionTests.cs",
            "RoslynSentinel.Tests.Tools.Basic/TestFactoryResolveTests.cs",
            "RoslynSentinel.Tests.Tools.Basic/ToolClassRegistrationTests.cs",
            "RoslynSentinel.Tests/Probes/TestSetupTimingProbe.cs",
        ]),
        ("The test double is the real manager over an in-memory file system, so tests run the real write path (plan_pwm_test_double_real_hub, Q13)",
        [
            "RoslynSentinel.Tests/Fakes/FakeWorkspaceManager.cs",
        ]),
        ("Deliberate end-to-end disk smoke test",
        [
            "RoslynSentinel.Tests.Engines.RoslynFeatures/RoslynFeatureWriteEndToEndTests.cs",
            "RoslynSentinel.Tests.Services.Basic/NamedArgumentsToolTests.cs",
            "RoslynSentinel.Tests.Services.Basic/SemanticFindReplaceToolTests.cs",
        ]),
        ("Factory or harness definition that can build the real manager",
        [
            "RoslynSentinel.Tests.Harness/ModelEvalFakeModelEnvironment.cs",
            "RoslynSentinel.Tests.ModelEval/ModelEvalMcpEnvironment.cs",
            "RoslynSentinel.Tests.ModelEval/ScenarioEnvironment.cs",
            "RoslynSentinel.Tests.Server/TestServiceProviderBuilder.cs",
            "RoslynSentinel.Tests.Support.Advanced/TestEnginesAdvanced.cs",
            "RoslynSentinel.Tests.Support.Basic/TestEngines.cs",
        ]),
        ("CreateProvider() for tools that take no workspace role, so the manager is never constructed",
        [
            "RoslynSentinel.Tests.Support.Basic/TestTools.cs",
        ]),
        ("[Explicit] ModelEval and replay end-to-end runs with a real disk load",
        [
            "RoslynSentinel.Tests.Harness/TranscriptReplayTests.cs",
            "RoslynSentinel.Tests.ModelEval.Live/ImplementationScenarioAgentTests.cs",
            "RoslynSentinel.Tests.ModelEval.Live/LargeResultPagingAgentTests.cs",
            "RoslynSentinel.Tests.ModelEval.Live/OrderPricingRefactorAgentTests.cs",
            "RoslynSentinel.Tests.ModelEval.Live/OrderPricingRefactorChainAgentTests.cs",
            "RoslynSentinel.Tests.ModelEval.Live/PlanImplementVerifyAgentTests.cs",
            "RoslynSentinel.Tests.ModelEval.Live/PlanOnlyAgentTests.cs",
            "RoslynSentinel.Tests.ModelEval.Live/PlanThenExecuteAgentTests.cs",
            "RoslynSentinel.Tests.ModelEval.Live/ShippingKindResumeAgentTests.cs",
            "RoslynSentinel.Tests.ModelEval.Live/ShippingKindSteppedAgentTests.cs",
            "RoslynSentinel.Tests.ModelEval.Live/SizeThresholdAgentTests.cs",
            "RoslynSentinel.Tests.ModelEval.Live/TranscriptResumeAgentTests.cs",
            "RoslynSentinel.Tests.ModelEval.Live/WholeFileRewriteAgentTests.cs",
            "RoslynSentinel.Tests.ModelEval/RunTestOnFixtureTests.cs",
            "RoslynSentinel.Tests.ModelEval/WideningGateMessageTests.cs",
        ]),
        ("Env-gated real-solution smoke tests (ROSLYN_SENTINEL_TEST_SLN); project is not in the solution file",
        [
            "RoslynSentinel.Tests.Integration/IntegrationThirtyFourTests.cs",
            "RoslynSentinel.Tests.Integration/IntegrationTwentyNineTests.cs",
        ]),
    ];

    [TestCase("class C { void M() { var m = new PersistentWorkspaceManager(null); } }")]
    [TestCase("class C { PersistentWorkspaceManager _m = new(null); }")]
    [TestCase("class C { void M() { var m = Support.Basic.TestEngines.PersistentWorkspaceManager(null); } }")]
    [TestCase("class C { void M() { var m = p.GetRequiredService<PersistentWorkspaceManager>(); } }")]
    [TestCase("class C { void M() { var p = TestEngines.CreateProvider(); } }")]
    [TestCase("class C { void M() { s.AddRoslynSentinelEnginesBasic(); if (x) { s.AddWorkspaceRoles(fake); } } }")]
    [TestCase("class C { void M() { ModelEvalMcpEnvironment.CreateAsync(d, true); } }")]
    [TestCase("class C { void M() { ModelEvalFakeModelEnvironment.CreateAsync(t, withFixture: true); } }")]
    public void FindRealManagerUses_DetectsEachRoute(string code)
    {
        Assert.That(FindRealManagerUses(CSharpSyntaxTree.ParseText(code).GetRoot()), Has.Count.EqualTo(1));
    }

    [TestCase("class C { void M() { /* new PersistentWorkspaceManager(null); */ var s = \"AddPersistentWorkspace()\"; } }")]
    [TestCase("class C { void M() { var l = p.GetService<ILogger<PersistentWorkspaceManager>>(); } }")]
    [TestCase("class C { void M() { var p = TestEngines.CreateProvider(manager); } }")]
    [TestCase("class C { void M() { s.AddRoslynSentinelEnginesBasic(); s.AddWorkspaceRoles(fake); } }")]
    [TestCase("class C { void M() { ModelEvalMcpEnvironment.CreateAsync(d, loadSolution: false); } }")]
    public void FindRealManagerUses_IgnoresCommentsAndFakeRoutes(string code)
    {
        Assert.That(FindRealManagerUses(CSharpSyntaxTree.ParseText(code).GetRoot()), Is.Empty);
    }

    [Test]
    public void RealWorkspaceManagerUsers_AreExactlyTheAllowedList()
    {
        var actual = MeasureUsers();
        var allowed = AllowedGroups.SelectMany(group => group.Files).ToList();

        var unlisted = actual.Where(entry => !allowed.Contains(entry.Key, StringComparer.Ordinal))
            .Select(entry => $"  {entry.Key} ({entry.Value})")
            .ToList();
        var stale = allowed.Where(file => !actual.ContainsKey(file)).Order(StringComparer.Ordinal).Select(file => "  " + file).ToList();

        var problems = new List<string>();
        if (unlisted.Count > 0)
        {
            problems.Add("Test file uses the real PersistentWorkspaceManager and is not on the allowed list. Use FakeWorkspaceManager, "
                + "or add the file to AllowedGroups under a reason:"
                + Environment.NewLine + string.Join(Environment.NewLine, unlisted));
        }

        if (stale.Count > 0)
        {
            problems.Add("ratchet can shrink: these listed files no longer use the real PersistentWorkspaceManager. Remove them from AllowedGroups:"
                + Environment.NewLine + string.Join(Environment.NewLine, stale));
        }

        if (allowed.Count != allowed.Distinct(StringComparer.Ordinal).Count())
        {
            problems.Add("AllowedGroups lists a file more than once.");
        }

        Assert.That(problems, Is.Empty, string.Join(Environment.NewLine + Environment.NewLine, problems));
    }
}
