using RoslynSentinel.Common;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Services.Basic;

// MoveMember unresolvedSites forwarding modes at the tool surface: the move applies with a kept [Obsolete] forwarder, then the
// retarget phase rewrites the call sites it can derive. Engine rules (initializer derivation, refusal reasons) are tested in
// Tests.Engines.Basic (ForwarderDeriveInitializerTests). In-memory (InMemoryWorkspace).
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MoveMemberUnresolvedSitesTests
{
    private const string FileName = "Refactor.cs";

    // Old holds a New field (the forwarder receiver) and one instance method M that moves to New.
    private const string RefactorSource = """
        namespace Shapes;

        public interface IWs
        {
        }

        public sealed class Ws : IWs
        {
        }

        public static class Make
        {
            public static T Create<T>(IWs ws) where T : class => (T)System.Activator.CreateInstance(typeof(T), ws)!;
        }

        public class New
        {
            public New(IWs ws)
            {
            }

            public int Base(int x) => x;
        }

        public class Old
        {
            private readonly New _new;

            public Old(IWs ws)
            {
                _new = new New(ws);
            }

            public int M(int x) => x + 1;
        }
        """;

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ForwardUnresolved_RetargetsResolvableSitesAndKeepsForwarderForTheRest()
    {
        const string callerA = """
            namespace Shapes;

            public class CallerA
            {
                private readonly New _new = new New(new Ws());
                private readonly Old _old = new Old(new Ws());

                public int Run() => _old.M(1);
            }
            """;
        const string callerB = """
            namespace Shapes;

            public class CallerB
            {
                private readonly Old _old = new Old(new Ws());

                public int Run() => _old.M(1);
            }
            """;
        using var workspace = InMemoryWorkspace.Create((FileName, RefactorSource), ("CallerA.cs", callerA), ("CallerB.cs", callerB));
        var callerBBefore = workspace.ReadText("CallerB.cs");
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf(FileName), sourceClassName: "Old", memberNames: ["M"], targetClassName: "New", unresolvedSites: UnresolvedSitesMode.forwardUnresolved));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var summary = result.SuccessData!;
        Assert.That(summary.ChangeId, Is.Not.Null, "The move and the retarget apply as two changes, each with a change id.");
        Assert.That(workspace.ReadText("CallerA.cs"), Does.Contain("_new.M(1)").And.Not.Contain("_old.M(1)"), "CallerA holds a New field, so its call site is rewritten.");
        Assert.That(workspace.ReadText("CallerB.cs"), Is.EqualTo(callerBBefore), "CallerB holds no New receiver, so its call site stays on the forwarder and the file is unchanged.");
        Assert.That(workspace.ReadText(FileName), Does.Contain("this._new.M(x)"), "The [Obsolete] forwarder stays for the site that could not be retargeted.");
        Assert.That(summary.OtherData.Any(item => item.Source == OtherDataItem.Sources.MoveMemberRetarget), Is.True, "The retarget phase reports through the MoveMemberRetarget source.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task IntroduceThenForward_IntroducesReceiverAndRemovesForwarders()
    {
        const string caller = """
            namespace Shapes;

            public class Caller
            {
                private readonly Old _old = new Old(new Ws());

                public int Run() => _old.M(1);
            }
            """;
        using var workspace = InMemoryWorkspace.Create((FileName, RefactorSource), ("Caller.cs", caller));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf(FileName), sourceClassName: "Old", memberNames: ["M"], targetClassName: "New", unresolvedSites: UnresolvedSitesMode.introduceThenForward));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var summary = result.SuccessData!;
        var callerText = workspace.ReadText("Caller.cs");
        Assert.That(callerText, Does.Contain("new New(new Ws())"), "The introduced receiver copies the holder's creation shape with the type swapped.");
        Assert.That(callerText, Does.Contain(".M(1)").And.Not.Contain("_old.M(1)"), "The call site is rewritten to the introduced receiver.");
        Assert.That(workspace.ReadText(FileName), Does.Not.Contain("Obsolete"), "Every reference was retargeted, so the forwarders are removed.");
        var changeIdItem = summary.OtherData.Single(item => item.Source == OtherDataItem.Sources.MoveMemberRetargetChangeId);
        Assert.That(changeIdItem.Message, Is.Not.Empty.And.Not.EqualTo(summary.ChangeId), "The second change id is reported as its own item.");
        var undone = summary.OtherData.Select(item => item.Fact).OfType<UndoChangeHint>().Select(fact => fact.ChangeId).ToList();
        Assert.That(undone, Is.EqualTo(new[] { changeIdItem.Message, summary.ChangeId }), "One undo fact per change, the retarget first.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    [Category("MessageTextSubject")]
    public async Task PartialRetargetWrite_ThrowsWithMoveStandingAndNoUndoOffer()
    {
        const string caller = """
            namespace Shapes;

            public class Caller
            {
                private readonly Old _old = new Old(new Ws());

                public int Run() => _old.M(1);
            }
            """;
        using var workspace = InMemoryWorkspace.Create((FileName, RefactorSource), ("Caller.cs", caller));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var partial = WriteFailureExceptions.From(
            new ResultError(FailureCode.WriteFailed, "partial"),
            new WriteFailure("partial", new Dictionary<RoslynSentinel.Common.Paths.FilePathWrapper, string>(), RollbackFailedFiles: ["Caller.cs"]));
        // The first apply is the phase 1 move; the second is the retarget.
        var applies = 0;
        workspace.Manager.BeforeApply = () =>
        {
            if (++applies == 2) { workspace.Manager.ApplyException = partial; }
            return Task.CompletedTask;
        };

        var thrown = await Assert.ThrowsAsync<PartialWriteException>(async () => await tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf(FileName), sourceClassName: "Old", memberNames: ["M"], targetClassName: "New", unresolvedSites: UnresolvedSitesMode.introduceThenForward));

        Assert.That(applies, Is.EqualTo(2));
        Assert.That(thrown!.ErrorCode, Is.EqualTo(FailureCode.WriteFailed));
        var note = thrown.OtherData!.Single(item => item.Source == "MoveMember");
        Assert.That(thrown.Message, Does.Contain("stays applied"));
        Assert.That(note.Message, Does.Contain("change "));
        Assert.That(thrown.OtherData!.Select(item => item.Fact).OfType<UndoChangeHint>(), Is.Empty, "An undo that would be refused is not offered.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task IntroduceThenForward_LocalHolder_KeepsForwarderAndListsGroup()
    {
        const string caller = """
            namespace Shapes;

            public class Caller
            {
                public int Run()
                {
                    var old = new Old(new Ws());
                    return old.M(1);
                }
            }
            """;
        using var workspace = InMemoryWorkspace.Create((FileName, RefactorSource), ("Caller.cs", caller));
        var callerBefore = workspace.ReadText("Caller.cs");
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf(FileName), sourceClassName: "Old", memberNames: ["M"], targetClassName: "New", unresolvedSites: UnresolvedSitesMode.introduceThenForward));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Caller.cs"), Is.EqualTo(callerBefore), "A local holder is not rewritten; its call site stays on the forwarder.");
        Assert.That(workspace.ReadText(FileName), Does.Contain("this._new.M(x)"), "The forwarder stays for the unresolved site.");
        Assert.That(result.SuccessData!.OtherData.Count(item => item.Source == OtherDataItem.Sources.MoveMemberRetarget), Is.EqualTo(2),
            "One summary item plus one per-file group line for the site left on the forwarder.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ForwardMode_NewClassTarget_LeavesCallersOnForwarders()
    {
        const string refactor = """
            namespace Shapes;

            public class Old
            {
                public int M(int x) => x + 1;
            }
            """;
        const string caller = """
            namespace Shapes;

            public class Caller
            {
                private readonly Old _old = new Old();

                public int Run() => _old.M(1);
            }
            """;
        using var workspace = InMemoryWorkspace.Create((FileName, refactor), ("Caller.cs", caller));
        var callerBefore = workspace.ReadText("Caller.cs");
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf(FileName), sourceClassName: "Old", memberNames: ["M"], targetClassName: "Fresh", unresolvedSites: UnresolvedSitesMode.forwardUnresolved));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Caller.cs"), Is.EqualTo(callerBefore), "The new target's forwarder is not recognised by the retarget, so the caller stays on it.");
        Assert.That(result.SuccessData!.OtherData.Any(item => item.Source == OtherDataItem.Sources.MoveMemberRetarget), Is.True, "The retarget phase reports through the MoveMemberRetarget source.");
        Assert.That(result.SuccessData.OtherData.Select(item => item.Fact).OfType<ForwarderRetargetHint>(), Is.Empty, "A retarget that would be refused again is not offered.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ForwardMode_WithKeepOldMember_IsRefusedInvalidArgument()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, RefactorSource));
        var before = workspace.ReadText(FileName);
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf(FileName), sourceClassName: "Old", memberNames: ["M"], targetClassName: "New", oldMember: MoveMemberOldMember.keepDelegator, unresolvedSites: UnresolvedSitesMode.forwardUnresolved));

        Assert.That(result.IsError, Is.True, "A forwarding mode with a keep oldMember must be refused.");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused forwarding mode must not write.");
        var sets = result.ErrorData!.Facts.OfType<RetryInputsHint>().SelectMany(retry => retry.Set).Select(pair => $"{pair.Key}={pair.Value}").ToList();
        Assert.That(sets, Is.EqualTo(new[] { "oldMember=remove", "unresolvedSites=refuse" }));

        var replayed = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf(FileName), sourceClassName: "Old", memberNames: ["M"], targetClassName: "New", oldMember: MoveMemberOldMember.remove, unresolvedSites: UnresolvedSitesMode.forwardUnresolved));
        Assert.That(replayed.IsError, Is.False, $"The oldMember retry must be accepted: {replayed.ErrorData?.Message}");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ForwardMode_WithAutoResolveCallSitesFalse_IsRefusedInvalidArgument()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, RefactorSource));
        var before = workspace.ReadText(FileName);
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf(FileName), sourceClassName: "Old", memberNames: ["M"], targetClassName: "New", autoResolveCallSites: false, unresolvedSites: UnresolvedSitesMode.forwardUnresolved));

        Assert.That(result.IsError, Is.True, "A forwarding mode with autoResolveCallSites false must be refused.");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "A refused forwarding mode must not write.");
        var sets = result.ErrorData!.Facts.OfType<RetryInputsHint>().SelectMany(retry => retry.Set).Select(pair => $"{pair.Key}={pair.Value}").ToList();
        Assert.That(sets, Is.EqualTo(new[] { "autoResolveCallSites=true", "unresolvedSites=refuse" }));

        var replayed = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf(FileName), sourceClassName: "Old", memberNames: ["M"], targetClassName: "New", autoResolveCallSites: true, unresolvedSites: UnresolvedSitesMode.forwardUnresolved));
        Assert.That(replayed.IsError, Is.False, $"The autoResolveCallSites retry must be accepted: {replayed.ErrorData?.Message}");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    [Category("MessageTextSubject")]
    public async Task ForwardMode_PropertyMember_IsRefusedBeforeAnyWrite()
    {
        const string refactor = """
            namespace Shapes;

            public interface IWs
            {
            }

            public sealed class Ws : IWs
            {
            }

            public class New
            {
                public New(IWs ws)
                {
                }
            }

            public class Old
            {
                private readonly New _new;

                public Old(IWs ws)
                {
                    _new = new New(ws);
                }

                public int Value { get; set; }
            }
            """;
        using var workspace = InMemoryWorkspace.Create((FileName, refactor));
        var before = workspace.ReadText(FileName);
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf(FileName), sourceClassName: "Old", memberNames: ["Value"], targetClassName: "New", unresolvedSites: UnresolvedSitesMode.forwardUnresolved));

        Assert.That(result.IsError, Is.True, "A property cannot keep a forwarder, so the forwarding mode must refuse it.");
        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.TargetIneligible));
        var retry = result.ErrorData!.Facts.OfType<RetryInputsHint>().Single();
        Assert.That(retry.Remove, Does.Contain("unresolvedSites"), "The retry is the plain move: without unresolvedSites the mode is refuse.");
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before), "The refusal happens before any write.");

        var replayed = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf(FileName), sourceClassName: "Old", memberNames: ["Value"], targetClassName: "New"));
        Assert.That(replayed.IsError, Is.False, $"The retried plain move must be accepted: {replayed.ErrorData?.Message}");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task RetargetPhaseCompileFailure_KeepsMoveAndReportsRefusal()
    {
        // New takes (IWs, int), so the derived receiver new New(new Ws()) does not bind in the retarget phase.
        const string refactor = """
            namespace Shapes;

            public interface IWs
            {
            }

            public sealed class Ws : IWs
            {
            }

            public class New
            {
                public New(IWs ws, int count)
                {
                }
            }

            public class Old
            {
                private readonly New _new;

                public Old(IWs ws)
                {
                    _new = new New(ws, 1);
                }

                public int M(int x) => x + 1;
            }
            """;
        const string caller = """
            namespace Shapes;

            public class Caller
            {
                private readonly Old _old = new Old(new Ws());

                public int Run() => _old.M(1);
            }
            """;
        using var workspace = InMemoryWorkspace.Create((FileName, refactor), ("Caller.cs", caller));
        var callerBefore = workspace.ReadText("Caller.cs");
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf(FileName), sourceClassName: "Old", memberNames: ["M"], targetClassName: "New", unresolvedSites: UnresolvedSitesMode.introduceThenForward));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var summary = result.SuccessData!;
        Assert.That(summary.ChangeId, Is.Not.Null, "The phase 1 move stays applied.");
        Assert.That(workspace.ReadText(FileName), Does.Contain("this._new.M(x)"), "The forwarder stays, so the caller still compiles.");
        Assert.That(workspace.ReadText("Caller.cs"), Is.EqualTo(callerBefore), "The retarget phase is refused as a whole; the caller is unchanged.");
        Assert.That(summary.OtherData.Any(item => item.Source == OtherDataItem.Sources.MoveMemberRetarget && item.Severity == FindingSeverity.Warning), Is.True,
            "The refused retarget phase is reported as a Warning through the MoveMemberRetarget source.");
        var later = summary.OtherData.Select(item => item.Fact).OfType<ForwarderRetargetHint>().Single();
        Assert.That(later.ClassName, Is.EqualTo("Old"));

        var replayed = await TestCall.Run(() => tools.RetargetForwarderCallersTool(reason: "test message", filePath: later.FilePath, className: later.ClassName, removeForwarders: true));
        Assert.That(replayed.IsError, Is.False, $"The later retarget call must be accepted: {replayed.ErrorData?.Message}");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task DryRun_ForwardMode_RunsOnlyThePreMovePhase()
    {
        const string caller = """
            namespace Shapes;

            public class Caller
            {
                private readonly Old _old = new Old(new Ws());

                public int Run() => _old.M(1);
            }
            """;
        using var workspace = InMemoryWorkspace.Create((FileName, RefactorSource), ("Caller.cs", caller));
        var refactorBefore = workspace.ReadText(FileName);
        var callerBefore = workspace.ReadText("Caller.cs");
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf(FileName), sourceClassName: "Old", memberNames: ["M"], targetClassName: "New", dryRun: true, unresolvedSites: UnresolvedSitesMode.introduceThenForward));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        var summary = result.SuccessData!;
        Assert.That(summary.DryRun, Is.True, "The summary must be flagged as a dry run.");
        Assert.That(summary.ChangeId, Is.Null, "A dry run applies nothing, so it has no change id.");
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(refactorBefore), "A dry run must not write the source file.");
        Assert.That(workspace.ReadText("Caller.cs"), Is.EqualTo(callerBefore), "A dry run must not write the caller.");
        Assert.That(summary.OtherData.Any(item => item.Source == OtherDataItem.Sources.MoveMemberRetarget), Is.True, "The retarget phase is reported as not previewed.");
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task IntroduceThenForward_GenericResolvedInitializer_ReportsRegistrationFact()
    {
        const string caller = """
            namespace Shapes;

            public class Caller
            {
                private readonly Old _old = Make.Create<Old>(new Ws());

                public int Run() => _old.M(1);
            }
            """;
        using var workspace = InMemoryWorkspace.Create((FileName, RefactorSource), ("Caller.cs", caller));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf(FileName), sourceClassName: "Old", memberNames: ["M"], targetClassName: "New", unresolvedSites: UnresolvedSitesMode.introduceThenForward));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Caller.cs"), Does.Contain("Make.Create<New>(new Ws())"), "The derived generic-helper receiver swaps the type argument.");
        Assert.That(workspace.ReadText(FileName), Does.Not.Contain("Obsolete"), "Every reference was retargeted, so the forwarders are removed.");
        // Three MoveMemberRetarget items: the phase summary, the old-class receiver note (forwarders were removed) and the
        // registration fact for the generic-helper initializer. The fact is identified by this count only (no typed field).
        Assert.That(result.SuccessData!.OtherData.Count(item => item.Source == OtherDataItem.Sources.MoveMemberRetarget), Is.EqualTo(3));
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ForwardUnresolved_GenericHolder_WritesNoInitializerAndNoRegistrationFact()
    {
        const string caller = """
            namespace Shapes;

            public class Caller
            {
                private readonly Old _old = Make.Create<Old>(new Ws());

                public int Run() => _old.M(1);
            }
            """;
        using var workspace = InMemoryWorkspace.Create((FileName, RefactorSource), ("Caller.cs", caller));
        var callerBefore = workspace.ReadText("Caller.cs");
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf(FileName), sourceClassName: "Old", memberNames: ["M"], targetClassName: "New", unresolvedSites: UnresolvedSitesMode.forwardUnresolved));

        Assert.That(result.IsError, Is.False, $"{result.ErrorData?.ErrorCode}: {result.ErrorData?.Message}");
        Assert.That(workspace.ReadText("Caller.cs"), Is.EqualTo(callerBefore), "Without a New receiver the holder is not rewritten and no initializer is derived.");
        // Two items: the phase summary and one per-file group line for the site left on the forwarder (no removal, no fact).
        Assert.That(result.SuccessData!.OtherData.Count(item => item.Source == OtherDataItem.Sources.MoveMemberRetarget), Is.EqualTo(2));
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task UnresolvedPropertySite_OffersNoForwardingRetry()
    {
        const string refactor = """
            namespace Shapes;

            public class New
            {
            }

            public class Old
            {
                public int Value { get; set; }
            }
            """;
        const string caller = """
            namespace Shapes;

            public class Caller
            {
                public int Run()
                {
                    var old = new Old();
                    return old.Value;
                }
            }
            """;
        using var workspace = InMemoryWorkspace.Create((FileName, refactor), ("Caller.cs", caller));
        var tools = RoslynSentinel.Tests.Support.Basic.TestServices.Create<RoslynSentinel.Services.Basic.Refactoring.CoreRefactoringService>(workspace.Manager);

        var result = await TestCall.Run(() => tools.MoveMemberTool(reason: "test message", sourceFilePath: workspace.PathOf(FileName), sourceClassName: "Old", memberNames: ["Value"], targetClassName: "New"));

        Assert.That(result.ErrorData?.ErrorCode, Is.EqualTo(FailureCode.UnresolvedCallSites), result.ErrorData?.Message);
        var retries = result.ErrorData!.Facts.OfType<RetryInputsHint>().ToList();
        Assert.That(retries.Where(retry => retry.Set.ContainsKey("unresolvedSites")), Is.Empty, "A property cannot keep a forwarder, so no forwarding retry is offered.");
        Assert.That(retries.Count(retry => retry.Set.ContainsKey("callSiteFixups")), Is.EqualTo(1));
    }
}
