// Coverage for plan_error_codes_follow_cause.md, slice (2): CodeTransformTools decides success from the engine
// result's Outcome, not from whether UpdatedText is empty. Runs the real tool class against the real engines
// resolved from the production registration, over an in-memory test solution.
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Experimental;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Tools.Experimental;

[TestFixture]
[Category("CodeTransformTools")]
public class CodeTransformToolsOutcomeTests
{
    private ServiceProvider _provider = null!;
    private IWorkspaceManager _workspace = null!;
    private CodeTransformTools _tools = null!;

    [SetUp]
    public void SetUp()
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddRoslynSentinelEnginesBasic();
        services.AddRoslynSentinelEnginesAdvanced();
        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.AddRoslynSentinelToolsAdvanced(
            services, ShippedToolsets.Resolve(new HashSet<string>(["Experimental"], StringComparer.OrdinalIgnoreCase)));

        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());
        _provider = services.BuildServiceProvider();
        _workspace = _provider.GetRequiredService<IWorkspaceManager>();
        _tools = _provider.GetRequiredService<CodeTransformTools>();
    }

    [TearDown]
    public void TearDown() => _provider.Dispose();

    // Absolute path: Generate (unlike the method-scope transforms) rejects an unvalidated relative path, and an
    // in-memory test solution has no root to resolve a relative one against.
    private string SetSource(string fileName, string source)
    {
        var path = Path.Combine(Path.GetTempPath(), "TestProj", fileName);
        _workspace.SetTestSolution(RoslynSentinel.Tests.TestSolutionBuilder.CreateSolutionWithProject("TestProj", [(path, source)]));
        return path;
    }

    // Both transforms rewrite the call sites a reference search finds, so they refuse while a project is unrestored.
    [TestCase("convert_method_to_property", "GetCount")]
    [TestCase("convert_out_params_to_value_tuple", "Split")]
    public async Task CallSiteRewritingTransform_UnrestoredProject_IsRefused(string transform, string methodName)
    {
        var directory = Directory.CreateTempSubdirectory("rs-unrestored-").FullName;
        try
        {
            var projectPath = Path.Combine(directory, "TestProj.csproj");
            await File.WriteAllTextAsync(projectPath, "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
            var path = Path.Combine(directory, "Counter.cs");
            var solution = RoslynSentinel.Tests.TestSolutionBuilder.CreateSolutionWithProject("TestProj",
                [(path, "public class Counter { public int GetCount() => 1; public void Split(out int a, out int b) { a = 1; b = 2; } }")]);
            _workspace.SetTestSolution(solution.WithProjectFilePath(solution.ProjectIds[0], projectPath));

            var result = await _tools.ApplyMethodCodeTransform("outcome test", path, methodName, transform);

            using (Assert.EnterMultipleScope())
            {
                Assert.That(result.IsError, Is.True);
                Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.PreconditionNotMet));
                Assert.That(result.ErrorData?.Facts, Has.Some.TypeOf<WorkspaceReloadHint>());
            }
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private const string CounterWithoutTargetMethod = @"
public class Counter
{
    private int _n;
    public void Other() { _n++; }
}";

    // The engines report facts (outcome, optional code, a short reason); the tool owns every word of guidance.
    // Each test pins one row of the per-tool behaviour table in the slice (2) rework.

    // (a) A tool whose own pre-guard branch was an ERROR keeps that error and its hand-written hint, now carrying
    // the engine's code (NotFound / TargetIneligible) instead of the generic Exception - and never the engine's
    // Message verbatim (this engine puts the WHOLE source file in it).
    [Test]
    public async Task ConvertMethodToIndexer_MethodNotFound_IsNotFoundErrorWithTheToolsHintAndNoSource()
    {
        var path = SetSource("Counter.cs", CounterWithoutTargetMethod);

        var result = await _tools.ApplyMethodCodeTransform("outcome test", path, "Missing", "convert_method_to_indexer");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound), "the engine's code, not the generic Exception");
        var message = result.ErrorData!.Message;
        Assert.That(message, Does.Not.Contain("private int _n"), "the engine puts the whole file in Message; it must not reach the agent");
        Assert.That(message.Length, Is.LessThan(600));
    }

    [Test]
    public async Task ConvertMethodToIndexer_TwoParameters_ReportsTheEnginesSpecificReason()
    {
        var path = SetSource("Counter.cs", "public class Counter\n{\n    public int Add(int a, int b) { return a + b; }\n}");

        var result = await _tools.ApplyMethodCodeTransform("outcome test", path, "Add", "convert_method_to_indexer");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible), "the engine throws TargetIneligible for a wrong parameter count, not NotFound");
        Assert.That(result.ErrorData!.Message, Does.Contain("exactly one parameter (has 2)"));
    }

    // OptimizeToValueTask puts its reason in UpdatedText ("// WARNING: ..." ahead of the whole file) and leaves
    // Message empty. The pre-guard tool shipped that text as the new file; the guard first produced an empty
    // "(CannotOptimize)." message. Now the engine throws ToolTargetIneligibleException, which the tool maps to
    // IsError with ErrorCode TargetIneligible and the engine's one-line reason, plus no source.
    [Test]
    public async Task OptimizeToValueTask_TooManyAwaits_IsTargetIneligibleWithTheEnginesReason()
    {
        var path = SetSource("Svc.cs", "using System.Threading.Tasks;\npublic class Svc\n{\n    public async Task<int> Work()\n    {\n        await Task.Delay(1);\n        await Task.Delay(2);\n        return 1;\n    }\n}");

        var result = await _tools.ApplyMethodCodeTransform("outcome test", path, "Work", "optimize_to_value_task");

        Assert.That(result.IsError, Is.True, "the warning-prefixed whole file must not be returned as the transformed source");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        var message = result.ErrorData!.Message;
        Assert.That(message, Does.Contain("Cannot safely convert to ValueTask: method has 2 await expressions."));
        Assert.That(message, Does.Not.Contain("public class Svc"));
        Assert.That(message, Does.Not.Contain("(CannotOptimize)."), "the empty-reason message of the reviewed-bad guard");
    }

    [Test]
    public async Task OptimizeToValueTask_MethodDoesNotReturnTask_IsTargetIneligibleWithoutTheSource()
    {
        var path = SetSource("Svc.cs", "public class Svc\n{\n    public int Plain() { return 1; }\n}");

        var result = await _tools.ApplyMethodCodeTransform("outcome test", path, "Plain", "optimize_to_value_task");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(result.ErrorData!.Message, Does.Contain("method does not return Task."));
        Assert.That(result.ErrorData.Message, Does.Not.Contain("public class Svc"), "this engine puts the whole file after the warning line");
    }

    [Test]
    public async Task ConvertStaticToExtension_AlreadyAnExtension_IsAnErrorNotTheUnchangedFileAsASuccess()
    {
        var path = SetSource("Ext.cs", "public static class Ext\n{\n    public static int Twice(this int x) { return x * 2; }\n}");

        var result = await _tools.ApplyMethodCodeTransform("outcome test", path, "Twice", "convert_static_to_extension");

        // The engine throws ToolTargetIneligibleException; the tool maps it to an IsError result.
        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(result.ErrorData!.Message, Does.Contain("The method must be static and have at least one parameter to become the 'this' parameter."));
    }

    // The engine throws ToolNotFoundException for a missing method; the tool maps it to an IsError result.
    [Test]
    public async Task AddGuardClauses_MethodNotFound_IsNotFoundError()
    {
        var path = SetSource("Counter.cs", CounterWithoutTargetMethod);

        var result = await _tools.ApplyMethodCodeTransform("outcome test", path, "Missing", "add_guard_clauses");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task OptimizeIndependentAwaits_MethodNotFound_IsNotFoundError()
    {
        var path = SetSource("Counter.cs", CounterWithoutTargetMethod);

        var result = await _tools.ApplyMethodCodeTransform("outcome test", path, "Missing", "optimize_independent_awaits");

        Assert.That(result.IsError, Is.True, "a missing method must be an error, not a success message");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        var message = result.ErrorData!.Message;
        Assert.That(message, Does.Contain("'Missing'"));
        Assert.That(message, Does.Not.Contain("public class Counter"), "the error must not echo the file source");
    }

    // The pre-guard tool used any non-empty UpdatedText, and this engine returns the unchanged file with a
    // nothing-to-do outcome: still a success carrying the transform result.
    [Test]
    public async Task ConvertLockToSemaphoreSlim_MethodWithoutLock_IsNotFoundError()
    {
        var path = SetSource("Counter.cs", "public class Counter\n{\n    private int _n;\n    public void Increment() { _n++; }\n}");

        var result = await _tools.ApplyMethodCodeTransform("outcome test", path, "Increment", "convert_lock_to_semaphore_slim");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData!.Message, Does.Contain("No lock statement found in method"));
    }

    [Test]
    public async Task AddGuardClauses_NoReferenceTypeParameters_StaysASuccess()
    {
        const string source = "public class Counter\n{\n    public int Twice(int x) { return x * 2; }\n}";
        var path = SetSource("Counter.cs", source);

        var result = await _tools.ApplyMethodCodeTransform("outcome test", path, "Twice", "add_guard_clauses");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData, Is.TypeOf<SourceTransformResult>());
        var transform = (SourceTransformResult)result.SuccessData!;
        Assert.That(transform.WroteToFile, Is.False);
        Assert.That(transform.WorkspaceUpdated, Is.False);
        Assert.That(transform.UpdatedSource, Is.EqualTo(source));
    }

    [Test]
    public async Task GenerateConstructor_ClassWithoutFields_StaysASuccess()
    {
        var path = SetSource("Empty.cs", "public class Empty\n{\n    public int P { get; set; }\n}");

        var result = await _tools.Generate(CodeTransformKind.generate_constructor, "outcome test", path, className: "Empty");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData, Is.TypeOf<string>());
        Assert.That((string)result.SuccessData!, Does.Contain("No fields to initialize in constructor"));
    }

    // (c) A genuine engine failure (Error / DocumentNotFound / SourceInvalid ...) is an error with the engine's
    // code, the engine's reason cut to one line, and the tool's hint.
    [Test]
    public async Task ConvertLockToSemaphoreSlim_MethodNotFound_IsNotFoundError()
    {
        var path = SetSource("Counter.cs", CounterWithoutTargetMethod);

        var result = await _tools.ApplyMethodCodeTransform("outcome test", path, "Missing", "convert_lock_to_semaphore_slim");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData!.Message, Does.Contain("Missing"));
    }

    [Test]
    public async Task GenerateConstructor_ClassNotFound_IsNotFoundError()
    {
        var path = SetSource("Counter.cs", CounterWithoutTargetMethod);

        var result = await _tools.Generate(CodeTransformKind.generate_constructor, "outcome test", path, className: "Missing");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task GenerateFluentBuilder_ClassNotFound_IsNotFoundErrorWithDeclarationFact()
    {
        var path = SetSource("Counter.cs", CounterWithoutTargetMethod);

        var result = await _tools.Generate(CodeTransformKind.generate_fluent_builder, "outcome test", path, className: "Missing");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData!.Message, Does.Contain("Missing"));
        DeclarationNotFoundAssert.HasHint(result.ErrorData!.Facts, DeclarationNotFoundHintKey.NoSimilarName, path);
    }

    [Test]
    public async Task GenerateFluentBuilder_ClassWithoutSettableMembers_IsTargetIneligible()
    {
        var path = SetSource("Service.cs", "public class Service\n{\n    public void Run() { }\n}");

        var result = await _tools.Generate(CodeTransformKind.generate_fluent_builder, "outcome test", path, className: "Service");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(result.ErrorData!.Message, Does.Contain("No settable public properties"));
    }

    [Test]
    public async Task GenerateTestScaffold_ClassNotFound_IsNotFoundError()
    {
        var path = SetSource("Counter.cs", CounterWithoutTargetMethod);

        var result = await _tools.Generate(CodeTransformKind.generate_test_scaffold, "outcome test", path, className: "Missing");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
        Assert.That(result.ErrorData!.Message, Does.Contain("Missing"));
    }

    [Test]
    public async Task GenerateFluentBuilder_ClassWithSettableProperty_StaysASuccess()
    {
        var path = SetSource("Item.cs", "public class Item\n{\n    public int P { get; set; }\n}");

        var result = await _tools.Generate(CodeTransformKind.generate_fluent_builder, "outcome test", path, className: "Item");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
    }

    // (d) AlreadyInTargetState is a success with an explicit message; nothing is written (the tool never
    // writes, and SuccessData carries no new file text).
    [Test]
    public async Task GenerateConstructor_ClassAlreadyHasConstructor_IsSuccessWithAlreadyInStateMessage()
    {
        var path = SetSource("MyService.cs", @"
public class MyService
{
    private readonly string _name;

    public MyService(string name)
    {
        _name = name;
    }
}");

        var result = await _tools.Generate(CodeTransformKind.generate_constructor, "outcome test", path, className: "MyService");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.Code, Is.Null);
        Assert.That(result.SuccessData, Is.TypeOf<string>());
        Assert.That((string)result.SuccessData!, Does.Contain("already in the requested state"));
    }

    // The Modified path must be unaffected by the outcome gate.
    [Test]
    public async Task GenerateConstructor_ClassWithFields_StillSucceedsWithTheGeneratedSummary()
    {
        var path = SetSource("EmailService.cs", @"
public class EmailService
{
    private readonly string _smtpHost;
    private readonly int _port;
}");

        var result = await _tools.Generate(CodeTransformKind.generate_constructor, "outcome test", path, className: "EmailService");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        Assert.That(result.SuccessData, Is.TypeOf<string>());
        Assert.That((string)result.SuccessData!, Does.Contain("Outcome"));
        Assert.That((string)result.SuccessData!, Does.Not.Contain("already in the requested state"));
        // DEFERRED (accepted 2026-10-22, finding #22): the generate_constructor success summary does not show the generated constructor text.
        // Left as-is on purpose until scheduled; do not re-raise in reviews.
    }

    [Test]
    public async Task ConvertLockToSemaphoreSlim_MethodWithLock_StillReturnsTheTransformedSource()
    {
        var path = SetSource("Counter.cs", @"
public class Counter
{
    private readonly object _gate = new object();
    private int _n;
    public void Increment()
    {
        lock (_gate)
        {
            _n++;
        }
    }
}");

        var result = await _tools.ApplyMethodCodeTransform("outcome test", path, "Increment", "convert_lock_to_semaphore_slim");

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var transform = (SourceTransformResult)result.SuccessData!;
        Assert.That(transform.UpdatedSource, Does.Contain("SemaphoreSlim"));
        Assert.That(transform.UpdatedSource, Does.Not.Contain("lock ("));
        Assert.That(transform.WroteToFile, Is.False);
    }

    // The engine THROWS ToolTargetIneligibleException for a non-interface base; the tool has no inner catch for it,
    // so the outer catch maps it via ToolErrorMapper. Pins that the actionable text reaches the caller with the
    // TargetIneligible code (not a generic or SolutionNotLoaded error) and leaks no stack trace.
    [Test]
    public async Task ConvertToBackgroundService_NonInterfaceBaseClass_ToolResultCarriesTheRefusalMessage()
    {
        var path = SetSource("W.cs", "public class Foo { }\npublic class W : Foo\n{\n}");

        var result = await _tools.ApplyClassCodeTransform("outcome test", path, "W", "convert_to_background_service");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(result.ErrorData!.Message, Does.Contain("already derives from 'Foo'"));
        Assert.That(result.ErrorData.Message, Does.Contain("Convert it manually or remove the base class first"));
        Assert.That(result.ErrorData.Message, Does.Not.Contain("   at "), "no stack trace in the tool result");
    }

    // An already-sorted class is a no-op: the tool must report it as a non-error AlreadyInTargetState message.
    [Test]
    public async Task SortMembers_AlreadySorted_ToolResultIsNonErrorAlreadyInStateMessage()
    {
        var path = SetSource("S.cs", "public class S\r\n{\r\n    public void A() { }\r\n    public void B() { }\r\n}");

        var result = await _tools.ApplyClassCodeTransform("outcome test", path, "S", "sort_members");

        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData, Is.TypeOf<string>());
        Assert.That((string)result.SuccessData!, Is.Not.Empty);
    }

    // A class whose properties already carry validation attributes is a no-op for add_validation_to_poco.
    [Test]
    public async Task AddValidationToPoco_AlreadyValidated_ToolResultIsNonErrorAlreadyInStateMessage()
    {
        var path = SetSource("P.cs", "using System.ComponentModel.DataAnnotations;\r\npublic class P\r\n{\r\n    [Required]\r\n    [StringLength(256)]\r\n    public string Name { get; set; } = \"\";\r\n}");

        var result = await _tools.ApplyClassCodeTransform("outcome test", path, "P", "add_validation_to_poco");

        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData, Is.TypeOf<string>());
        Assert.That((string)result.SuccessData!, Is.Not.Empty);
    }

    // A synchronous Task.Wait() is rewritten to await. The tool must return the rewritten text in a SourceTransformResult,
    // not the bare outcome name.
    [Test]
    public async Task OptimizeTaskWait_TaskWait_ToolResultIsRewrittenSourceTransformResult()
    {
        const string source = "using System.Threading.Tasks;\npublic class W\n{\n    public void M(Task t)\n    {\n        t.Wait();\n    }\n}";
        var path = SetSource("W.cs", source);

        var result = await _tools.ApplyFileCodeTransform("outcome test", path, "optimize_task_wait");

        Assert.That(result.IsError, Is.False);
        var transform = result.SuccessData as SourceTransformResult;
        Assert.That(transform, Is.Not.Null);
        Assert.That(transform!.UpdatedSource, Is.Not.EqualTo(source));
    }

    // A class with no ILogger.Log calls makes the engine return NoCandidatesFound with the unchanged, non-empty file
    // text. The tool must report that as its own success message, not as a transformed source.
    [Test]
    public async Task ConvertToSourceGeneratedLogging_NoLogCalls_ToolResultIsTheNoCallsSuccessMessage()
    {
        var path = SetSource("L.cs", "public class L\n{\n    public void M() { }\n}");

        var result = await _tools.ApplyClassCodeTransform("outcome test", path, "L", "convert_to_source_generated_logging");

        Assert.That(result.IsError, Is.False);
        Assert.That(result.SuccessData?.ToString(), Does.Contain("No ILogger.Log calls found"));
    }

    [Test]
    public async Task ApplyMethodCodeTransform_UnknownTransform_IsInvalidArgument()
    {
        var path = SetSource("Counter.cs", CounterWithoutTargetMethod);

        var result = await _tools.ApplyMethodCodeTransform("outcome test", path, "Other", "no_such_transform");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
    }

    // An unmatched contextSnippet on an otherwise unambiguous member is a warning, not a refusal: the engine still
    // converts and reports the warning, which the tool must carry as a Caution OtherData item.
    [Test]
    public async Task ApplyMethodCodeTransform_ConvertExpressionBodyWithWarning_CarriesCautionOtherDataItem()
    {
        const string source = "public class MyClass\n{\n    public string GetName()\n    {\n        return \"hello\";\n    }\n}";
        var path = SetSource("MyClass.cs", source);

        var result = await _tools.ApplyMethodCodeTransform("outcome test", path, "GetName", "convert_expression_body",
            direction: "ToExpressionBody", contextSnippet: "THIS_SNIPPET_DOES_NOT_EXIST_IN_FILE");

        Assert.That(result.IsError, Is.False);
        var transform = result.SuccessData as SourceTransformResult;
        Assert.That(transform, Is.Not.Null);
        var item = transform!.OtherData!.Single();
        Assert.That(item.Source, Is.EqualTo(OtherDataItem.Sources.ApplyMethodCodeTransform));
        Assert.That(item.Severity, Is.EqualTo(FindingSeverity.Caution));
    }

    [Test]
    public async Task ConvertOutParamsToValueTuple_MethodNotFound_IsNotFound()
    {
        var path = SetSource("Counter.cs", CounterWithoutTargetMethod);

        var result = await _tools.ApplyMethodCodeTransform("outcome test", path, "Missing", "convert_out_params_to_value_tuple");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task ConvertOutParamsToValueTuple_SingleOutParameter_IsTargetIneligible()
    {
        var path = SetSource("Parser.cs", "public class Parser\n{\n    public bool TryGet(out int value) { value = 1; return true; }\n}");

        var result = await _tools.ApplyMethodCodeTransform("outcome test", path, "TryGet", "convert_out_params_to_value_tuple");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
    }

    [Test]
    public async Task ConvertOutParamsToValueTuple_OverloadedName_RefusalOffersNoSelectorRetryCall()
    {
        var path = SetSource("Overloads.cs", "public class Parser\n{\n    public bool Parse(out int a, out int b) { a = 1; b = 2; return true; }\n    public bool Parse(out string a, out string b) { a = \"x\"; b = \"y\"; return true; }\n}");

        var result = await _tools.ApplyMethodCodeTransform("outcome test", path, "Parse", "convert_out_params_to_value_tuple");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.Ambiguous));
        var rows = result.ErrorData?.StructuredDetail?.OfType<AmbiguousCandidate>().ToList() ?? [];
        Assert.That(rows, Has.Count.GreaterThanOrEqualTo(2));
        Assert.That(result.ErrorData?.StructuredDetail?.Count, Is.EqualTo(rows.Count));
        foreach (var row in rows)
        {
            Assert.That(row.Selections is null or { Count: 0 }, Is.True);
            Assert.That(row.Call ?? string.Empty, Does.Not.Contain("contextSnippet"));
        }
    }

    // A refusal from the engine-result guard carries the targeted file as a fact, for the layer above to render.
    [Test]
    public void GuardEngineResult_Refusal_CarriesTheSourceOutlineFactWithTheFilePath()
    {
        var path = SetSource("Counter.cs", CounterWithoutTargetMethod);
        var resolved = _workspace.ResolveFromWire(path);
        var guard = typeof(CodeTransformTools).Assembly
            .GetType("RoslynSentinel.Tools.Experimental.EngineResultGuards", throwOnError: true)!
            .GetMethod("GuardEngineResult")!;
        var engineResult = new RoslynSentinel.Engines.Core.EditApplication.DocumentEditResult
        {
            Outcome = RoslynSentinel.Engines.Core.EditApplication.EditOutcome.NoCandidatesFound,
            FilePath = resolved,
        };

        var thrown = Assert.Throws<System.Reflection.TargetInvocationException>(() => guard.Invoke(null,
        [
            engineResult, "some_transform", "method 'M'", string.Empty,
            RoslynSentinel.Engines.Core.Support.NoOpHandling.Error("nothing to do."), resolved,
        ]));

        var error = RoslynSentinel.Services.Core.ToolErrorMapper.ToResultError(thrown!.InnerException!, _workspace, "some_transform");
        var fact = error.Facts.OfType<RoslynSentinel.Common.EngineHints.SourceOutlineHint>().Single();
        Assert.That(fact.FilePath, Is.EqualTo(resolved.ToString()));
        Assert.That(fact.Purpose, Is.EqualTo(RoslynSentinel.Common.EngineHints.SourceOutlinePurpose.LocateMember));
    }
}
