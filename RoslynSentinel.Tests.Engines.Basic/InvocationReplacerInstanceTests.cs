using Microsoft.CodeAnalysis;
using NUnit.Framework;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.SemanticReplace;

namespace RoslynSentinel.Tests.Engines.Basic;

/// <summary>
/// replaceInvocation between instance methods: the receiver template, and each case where a site is left alone.
/// Fixture justification: the speculative binding needs real compilations, built in memory by TestSolutionBuilder.CreateSolution (no disk writes).
/// Asserts are structural only: site roles, lines, After text and that skip reasons are non-empty; never message text.
/// </summary>
[TestFixture]
public sealed class InvocationReplacerInstanceTests
{
    private const string Old = "M:Inst.Service.Old(System.Int32)";
    private const string Moved = "M:Inst.Worker.Run(System.Int32)";
    private const string Renamed = "M:Inst.Service.New(System.Int32)";

    private static readonly string Root = Path.Combine(Path.GetTempPath(), "rs-replacer-instance-tests");

    private const string Types = """
        namespace Inst;

        public class Worker
        {
            public int Run(int value) => value;
        }

        public class Service
        {
            public Worker Inner { get; } = new Worker();
            public int Old(int value) => value;
            public int New(int value) => value;
            public Service Next() => this;
        }

        """;

    private static Task<SemanticReplaceOutcome> PlanAsync(string source, string oldId, string newId, string? receiver)
    {
        var solution = TestSolutionBuilder.CreateSolution(
            Root,
            new TestProjectSpec("InstProj", [], [new TestSourceFile("Inst.cs", source)]));
        return InvocationReplacer.PlanAsync(solution, oldId, newId, null, receiver, CancellationToken.None);
    }

    private static Task<SemanticReplaceOutcome> PlanUserAsync(string body, string newId, string? receiver) =>
        PlanAsync(Types + "public class User\n{\n    private readonly Service _service = new Service();\n" + body + "\n}\n", Old, newId, receiver);

    private static List<string> Rewritten(SemanticReplaceOutcome outcome) =>
        outcome.Sites.Where(site => site.Role == SemanticReplaceRole.Invocation).Select(site => site.After).ToList();

    private static List<SemanticReplaceSite> Skipped(SemanticReplaceOutcome outcome) =>
        outcome.Sites.Where(site => site.Role == SemanticReplaceRole.Unsupported).ToList();

    private static void AssertSkippedOnly(SemanticReplaceOutcome outcome)
    {
        Assert.That(Rewritten(outcome), Is.Empty);
        Assert.That(Skipped(outcome), Has.Count.EqualTo(1));
        Assert.That(Skipped(outcome)[0].UnsupportedReason, Is.Not.Empty);
        Assert.That(outcome.Changes, Is.Empty);
    }

    [Test]
    public async Task NoReceiverTemplate_RenamesOnly_ExplicitAndImplicitReceiver()
    {
        const string source = """
            namespace Inst;

            public class Service
            {
                public int Old(int value) => value;
                public int New(int value) => value;
                public int Bare() => Old(1);
                public int Explicit(Service other) => other.Old(Old(2));
            }
            """;

        var outcome = await PlanAsync(source, Old, Renamed, null);

        Assert.That(Skipped(outcome), Is.Empty);
        Assert.That(Rewritten(outcome), Is.EquivalentTo(new[] { "New(1)", "other.New(Old(2))", "New(2)" }));
        Assert.That(outcome.Changes.Values.Single(), Does.Contain("other.New(New(2))"));
    }

    [Test]
    public async Task ReceiverTemplate_WrapsTheOldReceiver_AlsoOneHoldingACall()
    {
        var outcome = await PlanUserAsync("public int A() => _service.Old(1);\npublic int B() => _service.Next().Old(2);", Moved, "{receiver}.Inner");

        Assert.That(Skipped(outcome), Is.Empty);
        Assert.That(Rewritten(outcome), Is.EquivalentTo(new[] { "_service.Inner.Run(1)", "_service.Next().Inner.Run(2)" }));
    }

    [Test]
    public async Task ReceiverTemplate_WithoutPlaceholder_DropsACallFreeReceiver()
    {
        var outcome = await PlanUserAsync("private Worker _worker = new Worker();\npublic int A() => _service.Old(1);", Moved, "_worker");

        Assert.That(Rewritten(outcome), Is.EquivalentTo(new[] { "_worker.Run(1)" }));
    }

    [Test]
    public async Task ImplicitReceiver_IsThisInTheTemplate()
    {
        const string source = """
            namespace Inst;

            public class Worker
            {
                public int Run(int value) => value;
            }

            public class Service
            {
                public Worker Inner { get; } = new Worker();
                public int Old(int value) => value;
                public int Bare() => Old(1);
            }
            """;

        var outcome = await PlanAsync(source, Old, Moved, "{receiver}.Inner");

        Assert.That(Rewritten(outcome), Is.EquivalentTo(new[] { "this.Inner.Run(1)" }));
    }

    [TestCase("public int? A(Service s) => s?.Old(1);", "{receiver}.Inner", TestName = "Skip_ConditionalAccess")]
    [TestCase("public int? A(User u) => u?._service.Old(1);", "{receiver}.Inner", TestName = "Skip_ConditionalAccessChain")]
    [TestCase("private Worker _worker = new Worker();\npublic int A() => _service.Next().Old(1);", "_worker", TestName = "Skip_DropsAReceiverHoldingACall")]
    [TestCase("private Worker Pick(Service a, Service b) => a.Inner;\npublic int A() => _service.Next().Old(1);", "Pick({receiver}, {receiver})", TestName = "Skip_RunsAReceiverCallTwice")]
    [TestCase("private Worker Pick(Service a) => a.Inner;\npublic int A() => _service.Next().Old(1);", "Pick({receiver})", TestName = "Skip_MovesAReceiverCallInEvaluationOrder")]
    [TestCase("public int A() => _service.Old(1);", "{receiver}.Missing", TestName = "Skip_DoesNotBind")]
    [TestCase("public System.Func<int, int> A() => _service.Old;", "{receiver}.Inner", TestName = "Skip_MethodGroup")]
    public async Task UnsafeSite_IsSkipped(string body, string receiver)
    {
        var outcome = await PlanUserAsync(body, Moved, receiver);

        AssertSkippedOnly(outcome);
    }

    [Test]
    public async Task ReceiverHoldingAnotherSourceCall_IsSkipped_InnerCallIsRewritten()
    {
        const string source = """
            namespace Inst;

            public class Service
            {
                public Service Old(int value) => this;
                public Service New(int value) => this;
                public Service Self => this;
                public Service Chain(Service s) => s.Old(1).Old(2);
            }
            """;

        var outcome = await PlanAsync(source, Old, Renamed, "{receiver}.Self");

        Assert.That(Rewritten(outcome), Is.EquivalentTo(new[] { "s.Self.New(1)" }));
        Assert.That(Skipped(outcome), Has.Count.EqualTo(1));
        Assert.That(outcome.Changes.Values.Single(), Does.Contain("s.Self.New(1).Old(2)"));
    }

    [Test]
    public async Task BaseCall_IsSkipped()
    {
        const string source = """
            namespace Inst;

            public class Service
            {
                public int Old(int value) => value;
                public int New(int value) => value;
            }

            public class Derived : Service
            {
                public int A() => base.Old(1);
            }
            """;

        var outcome = await PlanAsync(source, Old, Renamed, null);

        AssertSkippedOnly(outcome);
    }

    [Test]
    public async Task OverriddenSource_IsSkipped()
    {
        const string source = """
            namespace Inst;

            public class Service
            {
                public virtual int Old(int value) => value;
                public int New(int value) => value;
            }

            public class Derived : Service
            {
                public override int Old(int value) => value + 1;
            }

            public class User
            {
                public int A(Service s) => s.Old(1);
            }
            """;

        var outcome = await PlanAsync(source, Old, Renamed, null);

        AssertSkippedOnly(outcome);
    }

    [Test]
    public async Task ValueTypeWithChangedReceiver_IsSkipped()
    {
        const string source = """
            namespace Inst;

            public struct Counter
            {
                public void Old(int value) { }
                public void New(int value) { }
            }

            public class Holder
            {
                public Counter Count { get; }
            }

            public class User
            {
                public void A(Holder h, Counter c) => c.Old(1);
            }
            """;

        var changed = await PlanAsync(source, "M:Inst.Counter.Old(System.Int32)", "M:Inst.Counter.New(System.Int32)", "default(Holder).Count");
        var kept = await PlanAsync(source, "M:Inst.Counter.Old(System.Int32)", "M:Inst.Counter.New(System.Int32)", null);

        AssertSkippedOnly(changed);
        Assert.That(Rewritten(kept), Is.EquivalentTo(new[] { "c.New(1)" }));
    }

    [TestCase("")]
    [TestCase("{receiver}.")]
    [TestCase("{receiver}?.Inner")]
    [TestCase("{receiver}Inner")]
    [TestCase("_a // {receiver}")]
    public async Task MalformedReceiverTemplate_IsRefused(string receiver)
    {
        await Assert.ThrowsAsync<InvalidArgumentException>(() => PlanUserAsync("public int A() => _service.Old(1);", Moved, receiver));
    }

    [Test]
    public async Task ReceiverWithStaticMethods_IsRefused_AndSoIsAStaticInstanceMix()
    {
        const string source = """
            namespace Inst;

            public class Service
            {
                public static int Old(int value) => value;
                public static int New(int value) => value;
                public int Instance(int value) => value;
            }
            """;

        await Assert.ThrowsAsync<InvalidArgumentException>(() => PlanAsync(source, Old, Renamed, "{receiver}"));
        await Assert.ThrowsAsync<TargetIneligibleException>(() => PlanAsync(source, Old, "M:Inst.Service.Instance(System.Int32)", null));
    }
}
