using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

// Tool-level tests of RetargetForwarderCallers on InMemoryWorkspace: error-code mapping for unknown and forwarder-free
// classes, dry run versus apply, and the all-or-nothing compile gate.
// Asserts are structured fields (error code, applied summary, unresolved count, file paths, file text), never message text.
[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("RetargetForwarderCallers")]
public sealed class RetargetForwarderCallersToolTests
{
    private const string ShapesFileName = "Shapes.cs";

    // Old forwards M to Target. Caller holds an Old field and, in the apply fixture, a Target field to retarget onto.
    private const string ShapesSource = """
        namespace Shapes;

        public class Target
        {
            public void M(int x)
            {
            }
        }

        public class Old
        {
            private readonly Target _target = new Target();

            [System.Obsolete("Use Target.M")] public void M(int x) => _target.M(x);
        }

        public class Caller
        {
            private readonly Old _old = new Old();
            private readonly Target _current = new Target();

            public void Run()
            {
                _old.M(1);
            }
        }
        """;

    // Caller holds only an Old field, so the tool must introduce a Target field, which the template makes invalid.
    private const string ShapesSourceWithoutTargetField = """
        namespace Shapes;

        public class Target
        {
            public void M(int x)
            {
            }
        }

        public class Old
        {
            private readonly Target _target = new Target();

            [System.Obsolete("Use Target.M")] public void M(int x) => _target.M(x);
        }

        public class Caller
        {
            private readonly Old _old = new Old();

            public void Run()
            {
                _old.M(1);
            }
        }
        """;

    private const string PlainSource = """
        namespace N;

        public class Plain
        {
            public int Get(int x) => x;
        }
        """;

    [Test]
    public async Task UnknownClass_ReturnsNotFound()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, ShapesSource));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.RetargetForwarderCallersTool(reason: "test message", filePath: workspace.PathOf(ShapesFileName), className: "Missing"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.NotFound));
    }

    [Test]
    public async Task ClassWithoutForwarders_ReturnsTargetIneligible()
    {
        using var workspace = InMemoryWorkspace.Create(("Plain.cs", PlainSource));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var original = workspace.ReadText("Plain.cs");

        var result = await TestCall.Run(() => tools.RetargetForwarderCallersTool(reason: "test message", filePath: workspace.PathOf("Plain.cs"), className: "Plain"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        Assert.That(workspace.ReadText("Plain.cs"), Is.EqualTo(original), "A refused call must not write.");
    }

    [Test]
    public async Task DryRun_WritesNothing_ReturnsDiff()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, ShapesSource));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var original = workspace.ReadText(ShapesFileName);

        var result = await TestCall.Run(() => tools.RetargetForwarderCallersTool(reason: "test message", filePath: workspace.PathOf(ShapesFileName), className: "Old", dryRun: true, returnDiff: true));

        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(result.SuccessData!.Applied.DryRun, Is.True);
        Assert.That(result.SuccessData.Applied.Diff, Is.Not.Null.And.Not.Empty, "returnDiff must return the diff of the dry run.");
        Assert.That(workspace.ReadText(ShapesFileName), Is.EqualTo(original), "A dry run must not write the source.");
    }

    [Test]
    public async Task Apply_WritesRetargetedFile()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, ShapesSource));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var original = workspace.ReadText(ShapesFileName);
        var sourcePath = workspace.PathOf(ShapesFileName);

        var result = await TestCall.Run(() => tools.RetargetForwarderCallersTool(reason: "test message", filePath: sourcePath, className: "Old"));

        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(result.SuccessData!.Applied.DryRun, Is.False);
        Assert.That(result.SuccessData.Unresolved.Count, Is.Zero, "Every call through the holder field must be retargeted.");
        Assert.That(result.SuccessData.Applied.AffectedFiles.Select(f => f.Absolute).ToList(), Does.Contain(sourcePath), "The applied change must list the file.");
        Assert.That(workspace.ReadText(ShapesFileName), Is.Not.EqualTo(original), "The apply must change the source.");
        Assert.That(workspace.ReadText(ShapesFileName), Does.Contain("_current.M(1);"), "The call must move to the Target receiver.");
    }

    // Old.Count forwards to Target.Count through the private holder _target; LoadTracking is its public accessor.
    private const string PropertyShapesSource = """
        namespace Shapes;

        public class Target
        {
            public int Count { get; set; }
        }

        public class Old
        {
            private readonly Target _target = new Target();

            public Target LoadTracking => _target;

            public int Count { get => _target.Count; set => _target.Count = value; }
        }

        public class Caller
        {
            private readonly Old _old = new Old();

            public int Run()
            {
                _old.Count += 1;
                return _old.Count;
            }
        }
        """;

    [Test]
    public async Task PropertyForwarder_DryRunThenApply_InsertsAccessor()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, PropertyShapesSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var original = workspace.ReadText(ShapesFileName);
        var sourcePath = workspace.PathOf(ShapesFileName);
        var accessors = new Dictionary<string, string> { ["Count"] = "LoadTracking" };

        var preview = await TestCall.Run(() => tools.RetargetForwarderCallersTool(reason: "test message", filePath: sourcePath, className: "Old", memberNames: new[] { "Count" }, dryRun: true, propertyAccessors: accessors));

        Assert.That(preview.IsError, Is.False, $"error: {preview.ErrorData?.Message}");
        Assert.That(preview.SuccessData!.Applied.DryRun, Is.True);
        Assert.That(preview.SuccessData.Retargeted.Count, Is.EqualTo(2));
        Assert.That(preview.SuccessData.Unresolved, Is.Empty);
        Assert.That(workspace.ReadText(ShapesFileName), Is.EqualTo(original), "A dry run must not write the source.");

        var applied = await TestCall.Run(() => tools.RetargetForwarderCallersTool(reason: "test message", filePath: sourcePath, className: "Old", memberNames: new[] { "Count" }, propertyAccessors: accessors));

        Assert.That(applied.IsError, Is.False, $"error: {applied.ErrorData?.Message}");
        Assert.That(applied.SuccessData!.Applied.DryRun, Is.False);
        Assert.That(applied.SuccessData.Retargeted.Count, Is.EqualTo(2));
        Assert.That(applied.SuccessData.Unresolved, Is.Empty);
        Assert.That(applied.SuccessData.Forwarders.Single().Kind, Is.EqualTo(ForwarderDispositionKind.KeptRemovalNotRequested));
        var text = workspace.ReadText(ShapesFileName);
        Assert.That(text, Does.Contain("_old.LoadTracking.Count += 1;"));
        Assert.That(text, Does.Contain("return _old.LoadTracking.Count;"));
    }

    [Test]
    public async Task PropertyForwarder_WithoutAccessor_ListsMissingAccessorAndWritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, PropertyShapesSource));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var original = workspace.ReadText(ShapesFileName);

        var result = await TestCall.Run(() => tools.RetargetForwarderCallersTool(reason: "test message", filePath: workspace.PathOf(ShapesFileName), className: "Old", memberNames: new[] { "Count" }));

        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(result.SuccessData!.Retargeted, Is.Empty);
        Assert.That(result.SuccessData.Unresolved.Select(site => site.Reason), Is.All.EqualTo(RetargetRefusalReason.MissingAccessor));
        Assert.That(result.SuccessData.Unresolved.Count, Is.EqualTo(2));
        Assert.That(result.SuccessData.RefusedMembers.Count, Is.EqualTo(1));
        Assert.That(workspace.ReadText(ShapesFileName), Is.EqualTo(original), "Nothing was retargeted, so nothing is written.");
    }

    [Test]
    public async Task GateFailure_WritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, ShapesSourceWithoutTargetField));
        var tools =RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);
        var original = workspace.ReadText(ShapesFileName);

        // The introduced Target field gets an initializer that does not compile, so the compile gate rejects the whole change.
        var templates = new Dictionary<string, string> { ["Target"] = "new DoesNotExist({arg1})" };
        var result = await TestCall.Run(() => tools.RetargetForwarderCallersTool(reason: "test message", filePath: workspace.PathOf(ShapesFileName), className: "Old", introduceInitializers: templates));

        Assert.That(result.IsError, Is.True, "A change whose introduced initializer does not compile must be an error.");
        Assert.That(workspace.ReadText(ShapesFileName), Is.EqualTo(original), "A gate failure must not write the source.");
    }

    [Test]
    public async Task NoInitializerOption_CarriesDeriveRetry()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, ShapesSourceWithoutTargetField));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.RetargetForwarderCallersTool(reason: "test message", filePath: workspace.PathOf(ShapesFileName), className: "Old"));

        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(result.SuccessData!.Unresolved, Has.Count.EqualTo(1));
        var retry = result.SuccessData.Facts.OfType<RetryInputsHint>().Single();
        Assert.That(retry.Set, Is.EqualTo(new Dictionary<string, string> { ["deriveInitializers"] = "true" }));
        Assert.That(retry.Remove, Is.Empty);

        var replay = await TestCall.Run(() => tools.RetargetForwarderCallersTool(reason: "test message", filePath: workspace.PathOf(ShapesFileName), className: "Old", deriveInitializers: true));

        Assert.That(replay.IsError, Is.False, $"error: {replay.ErrorData?.Message}");
        Assert.That(replay.SuccessData!.Unresolved, Is.Empty);
        Assert.That(replay.SuccessData.IntroducedFields, Has.Count.EqualTo(1));
        Assert.That(replay.SuccessData.Facts, Is.Empty);
    }

    [Test]
    public async Task DerivationResolvesNothing_CarriesNoRetry()
    {
        // The receiver is a parameter, not a holder field, so there is no initializer to derive from.
        var source = ShapesSourceWithoutTargetField.Replace("public void Run()", "public void Run(Old given)").Replace("_old.M(1);", "given.M(1);");
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.RetargetForwarderCallersTool(reason: "test message", filePath: workspace.PathOf(ShapesFileName), className: "Old"));

        Assert.That(result.IsError, Is.False, $"error: {result.ErrorData?.Message}");
        Assert.That(result.SuccessData!.Unresolved, Has.Count.EqualTo(1));
        Assert.That(result.SuccessData.Facts, Is.Empty);
    }
}
