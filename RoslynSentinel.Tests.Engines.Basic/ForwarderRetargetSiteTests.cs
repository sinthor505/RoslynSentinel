using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using System.Threading;

namespace RoslynSentinel.Tests.Engines.Basic;

// Pins ForwarderRetargetEngine.RetargetAsync per call site: the receiver rewrite, the static qualifier rewrite, the typed
// refusal reasons, call-site fixup precedence and partial application. The engine does not apply changes, so the
// assertions read the new document text from result.Changes and the typed result fields.
[TestFixture]
public class ForwarderRetargetSiteTests
{
    private const string ShapesFileName = "Shapes.cs";
    private const string OtherFileName = "Other.cs";

    // Target is the type Old.M forwards to. Unrelated is a type that is never a receiver candidate for Old.M.
    // Old is the class being retargeted. Caller holds the call sites under test.
    private static string ShapesSource(string callerFields, string callerMembers, string oldMembers = "") =>
        $$"""
        namespace Shapes;

        public class Target
        {
            public void M(int x)
            {
            }
        }

        public class Unrelated
        {
            public void M(int x)
            {
            }
        }

        public class Old
        {
            private readonly Target _target = new Target();

            [System.Obsolete("Use Target.M")] public void M(int x) => _target.M(x);

            {{oldMembers}}
        }

        public class Caller
        {
            private readonly Old _old = new Old();
            {{callerFields}}

            {{callerMembers}}
        }
        """;

    private static string RefusedShapeSource(string shape) => shape switch
    {
        "NonSimpleReceiver" => ShapesSource(string.Empty, "public void Run() { Create().M(1); } private static Old Create() => new Old();"),
        "MethodGroup" => ShapesSource(string.Empty, "public void Run() { Action<int> action = _old.M; }"),
        "NameOfUse" => ShapesSource(string.Empty, "public void Run() { var name = nameof(_old.M); }"),
        "ConditionalAccess" => ShapesSource(string.Empty, "public void Run() { _old?.M(1); }"),
        "DocCommentReference" => ShapesSource(string.Empty, "/// <summary>See <see cref=\"Old.M(int)\"/>.</summary>\npublic void Run() { }"),
        "InsideOldClass" => ShapesSource(string.Empty, string.Empty, "public void Twice() => M(2);"),
        _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, "Unknown refused shape."),
    };

    [Test]
    public async Task InstanceForwarder_ReceiverRetargeted_ArgsAndNameUnchanged()
    {
        var source = ShapesSource(
            "private readonly Target _current = new Target();",
            "public void Run() { _old.M(1); } public Old Expose() => _old;");
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));
        var original = workspace.ReadText(ShapesFileName);

        var result = await RetargetOldAsync(workspace, ShapesFileName, null);

        Assert.That(result.Retargeted.Count, Is.EqualTo(1));
        Assert.That(ChangedTextOf(result, ShapesFileName, workspace), Is.EqualTo(original.Replace("_old.M(1);", "_current.M(1);")));
    }

    [Test]
    public async Task StaticForwarder_QualifierReplaced()
    {
        const string source = """
            namespace Shapes;

            public class Target
            {
                public static void M(int x)
                {
                }
            }

            public class Old
            {
                [System.Obsolete("Use Target.M")] public static void M(int x) => Target.M(x);
            }

            public class Caller
            {
                public void Run()
                {
                    Old.M(1);
                }
            }
            """;
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));
        var original = workspace.ReadText(ShapesFileName);

        var result = await RetargetOldAsync(workspace, ShapesFileName, null);

        Assert.That(result.Retargeted.Count, Is.EqualTo(1));
        Assert.That(ChangedTextOf(result, ShapesFileName, workspace), Is.EqualTo(original.Replace("Old.M(1);", "Target.M(1);")));
    }

    [Test]
    public async Task TwoInstancesOfNewType_Ambiguous_SiteUntouched_CandidatesListed()
    {
        var source = ShapesSource(
            "private readonly Target _first = new Target();\n            private readonly Target _second = new Target();",
            "public void Run() { _old.M(1); }");
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));
        var original = workspace.ReadText(ShapesFileName);

        var result = await RetargetOldAsync(workspace, ShapesFileName, null);

        Assert.That(result.Retargeted, Is.Empty);
        var unresolved = result.Unresolved.Single();
        Assert.That(unresolved.Reason, Is.EqualTo(RetargetRefusalReason.Ambiguous));
        Assert.That(unresolved.RelatedNames, Is.EquivalentTo(new[] { "_first", "_second" }));
        Assert.That(ChangedTextOf(result, ShapesFileName, workspace), Is.EqualTo(original));
    }

    [Test]
    public async Task NoCandidate_NoTemplates_SiteReportedAndUntouched()
    {
        var source = ShapesSource(string.Empty, "public void Run() { _old.M(1); }");
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));
        var original = workspace.ReadText(ShapesFileName);

        var result = await RetargetOldAsync(workspace, ShapesFileName, null);

        Assert.That(result.Retargeted, Is.Empty);
        Assert.That(result.Unresolved.Single().Reason, Is.EqualTo(RetargetRefusalReason.NoCandidateIntroducible));
        Assert.That(ChangedTextOf(result, ShapesFileName, workspace), Is.EqualTo(original));
    }

    [Test]
    public async Task CallSiteFixups_PrecedenceExactThenFileThenGlobal()
    {
        // Three unresolved sites: Shapes.cs line of _old.M(1) has an exact key, _old.M(2) only the per-file key, and
        // Other.cs _old.M(3) only the global key. Every site has no candidate, so the fixup supplies the receiver.
        var source = ShapesSource(
            "private static readonly Unrelated _exactRecv = new Unrelated();\n            private static readonly Unrelated _fileRecv = new Unrelated();",
            "public void Run()\n            {\n                _old.M(1);\n                _old.M(2);\n            }");
        const string otherSource = """
            namespace Shapes;

            public class Caller2
            {
                private static readonly Unrelated _globalRecv = new Unrelated();
                private readonly Old _old = new Old();

                public void Run()
                {
                    _old.M(3);
                }
            }
            """;
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source), (OtherFileName, otherSource));
        var exactLine = LineOf(source, "_old.M(1);");
        var shapesPath = workspace.PathOf(ShapesFileName);
        var fixups = new Dictionary<string, string>
        {
            [$"{shapesPath}:{exactLine}"] = "_exactRecv",
            [$"{shapesPath}:*"] = "_fileRecv",
            ["*"] = "_globalRecv",
        };

        var result = await RetargetOldAsync(workspace, ShapesFileName, fixups);

        Assert.That(result.Retargeted.Count, Is.EqualTo(3));
        var shapesText = ChangedTextOf(result, ShapesFileName, workspace);
        Assert.That(shapesText, Does.Contain("_exactRecv.M(1);"));
        Assert.That(shapesText, Does.Contain("_fileRecv.M(2);"));
        Assert.That(shapesText, Does.Not.Contain("_globalRecv"));
        Assert.That(ChangedTextOf(result, OtherFileName, workspace), Does.Contain("_globalRecv.M(3);"));
    }

    [Test]
    public async Task Fixup_DoesNotOverwriteResolvedSite()
    {
        var source = ShapesSource(
            "private readonly Target _current = new Target();",
            "public void Run() { _old.M(1); } public Old Expose() => _old;");
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));
        var original = workspace.ReadText(ShapesFileName);
        var fixups = new Dictionary<string, string> { ["*"] = "_fixup" };

        var result = await RetargetOldAsync(workspace, ShapesFileName, fixups);

        Assert.That(result.Retargeted.Single().NewText, Is.EqualTo("_current"));
        Assert.That(ChangedTextOf(result, ShapesFileName, workspace), Is.EqualTo(original.Replace("_old.M(1);", "_current.M(1);")));
    }

    [Test]
    public async Task FixupValueNew_Refused()
    {
        var source = ShapesSource(string.Empty, "public void Run() { _old.M(1); }");
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));
        var original = workspace.ReadText(ShapesFileName);
        var fixups = new Dictionary<string, string> { ["*"] = "new" };

        var result = await RetargetOldAsync(workspace, ShapesFileName, fixups);

        Assert.That(result.Retargeted, Is.Empty);
        Assert.That(result.Unresolved.Single().Reason, Is.EqualTo(RetargetRefusalReason.ReceiverNeedsFixup));
        Assert.That(ChangedTextOf(result, ShapesFileName, workspace), Is.EqualTo(original));
    }

    // A parameter of the old type is a second holder, as much as a field is.
    [Test]
    public async Task OldFieldAndOldParameter_LoneCandidate_SiteUnresolved()
    {
        var source = ShapesSource(
            "private readonly Target _current = new Target();",
            "public void Run(Old other) { other.M(1); }");
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));
        var original = workspace.ReadText(ShapesFileName);

        var result = await RetargetOldAsync(workspace, ShapesFileName, null);

        Assert.That(result.Retargeted, Is.Empty);
        var unresolved = result.Unresolved.Single();
        Assert.That(unresolved.Reason, Is.EqualTo(RetargetRefusalReason.Ambiguous));
        Assert.That(unresolved.RelatedNames, Is.EqualTo(new[] { "_current" }));
        Assert.That(ChangedTextOf(result, ShapesFileName, workspace), Is.EqualTo(original));
    }

    [TestCase("NonSimpleReceiver", RetargetRefusalReason.NonSimpleReceiver)]
    [TestCase("MethodGroup", RetargetRefusalReason.MethodGroup)]
    [TestCase("NameOfUse", RetargetRefusalReason.NameOfUse)]
    [TestCase("ConditionalAccess", RetargetRefusalReason.ConditionalAccess)]
    [TestCase("DocCommentReference", RetargetRefusalReason.DocCommentReference)]
    [TestCase("InsideOldClass", RetargetRefusalReason.InsideOldClass)]
    public async Task RefusedShape_YieldsReasonAndNoEdit(string shape, RetargetRefusalReason expected)
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, RefusedShapeSource(shape)));
        var original = workspace.ReadText(ShapesFileName);

        var result = await RetargetOldAsync(workspace, ShapesFileName, null);

        Assert.That(result.Retargeted, Is.Empty);
        Assert.That(result.Unresolved.Single().Reason, Is.EqualTo(expected));
        Assert.That(ChangedTextOf(result, ShapesFileName, workspace), Is.EqualTo(original));
    }

    [Test]
    public async Task PartialApplication_ResolvedApplied_UnresolvedListed()
    {
        var source = ShapesSource(
            "private readonly Target _current = new Target();",
            "public void Run()\n            {\n                _old.M(1);\n                _old?.M(2);\n            }");
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));

        var result = await RetargetOldAsync(workspace, ShapesFileName, null);

        Assert.That(result.Retargeted.Count, Is.EqualTo(1));
        Assert.That(result.Unresolved.Count, Is.EqualTo(1));
        Assert.That(result.Unresolved[0].Reason, Is.EqualTo(RetargetRefusalReason.ConditionalAccess));
        var text = ChangedTextOf(result, ShapesFileName, workspace);
        Assert.That(text, Does.Contain("_current.M(1);"));
        Assert.That(text, Does.Contain("_old?.M(2);"));
    }

    // Old implements IHealth but not IDrift; Fake implements both with one method, which makes reference search cascade
    // from Old.M to IDrift.M and Fake.M.
    private static string TwoInterfaceSource(string callerFields, string callerBody) =>
        $$"""
    namespace Shapes;

    public class Target
    {
        public void M(int x)
        {
        }
    }

    public interface IHealth
    {
        void M(int x);
    }

    public interface IDrift
    {
        void M(int x);
    }

    public class Old : IHealth
    {
        private readonly Target _target = new Target();

        [System.Obsolete("Use Target.M")] public void M(int x) => _target.M(x);
    }

    public class Fake : IHealth, IDrift
    {
        public void M(int x)
        {
        }
    }

    public class Caller
    {
        {{callerFields}}

        public void Run()
        {
            {{callerBody}}
        }
    }
    """;

    private const string UnrelatedFields = "private readonly IDrift _drift = new Fake();\n    private readonly Fake _fake = new Fake();";

    private const string UnrelatedCalls = "_drift.M(1);\n        _fake.M(2);";

    [Test]
    public async Task UnrelatedInterfaceAndFakeCalls_NoRowAndNotCounted()
    {
        var source = TwoInterfaceSource(UnrelatedFields, UnrelatedCalls);
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));

        var result = await RetargetOldAsync(workspace, ShapesFileName, null);

        Assert.That(result.Unresolved, Is.Empty);
        Assert.That(result.Retargeted, Is.Empty);
        Assert.That(result.Forwarders.Single().RemainingReferences, Is.EqualTo(0));
    }

    [Test]
    public async Task LoneCandidate_CallOnUnrelatedFake_NotRewritten()
    {
        var source = TwoInterfaceSource("private readonly Target _current = new Target();\n    private readonly Fake _fake = new Fake();", "_fake.M(1);");
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));
        var original = workspace.ReadText(ShapesFileName);

        var result = await RetargetOldAsync(workspace, ShapesFileName, null);

        Assert.That(result.Retargeted, Is.Empty);
        Assert.That(result.Unresolved, Is.Empty);
        Assert.That(ChangedTextOf(result, ShapesFileName, workspace), Is.EqualTo(original));
    }

    [Test]
    public async Task CallThroughImplementedInterface_ReceiverNotOldClass_CountedAndNotRewritten()
    {
        var source = TwoInterfaceSource("private readonly IHealth _health = new Old();\n    private readonly Target _current = new Target();", "_health.M(1);");
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));
        var original = workspace.ReadText(ShapesFileName);
        var fixups = new Dictionary<string, string> { ["*"] = "_current" };

        var result = await RetargetOldAsync(workspace, ShapesFileName, fixups);

        Assert.That(result.Retargeted, Is.Empty);
        var unresolved = result.Unresolved.Single();
        Assert.That(unresolved.Reason, Is.EqualTo(RetargetRefusalReason.ReceiverNotOldClass));
        Assert.That(unresolved.IgnoredFixupKey, Is.EqualTo("*"));
        Assert.That(result.Forwarders.Single().RemainingReferences, Is.EqualTo(1));
        Assert.That(ChangedTextOf(result, ShapesFileName, workspace), Is.EqualTo(original));
    }

    // Cascade needs Old.M to implement an interface member, so a linked forwarder is always a contract member.
    [Test]
    public async Task RemoveForwarders_OnlyUnrelatedCalls_KeptContractMemberWithNoReferences()
    {
        var source = TwoInterfaceSource(UnrelatedFields, UnrelatedCalls);
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));
        var engine = TestEngines.ForwarderRetargetEngine(workspace.Manager);

        var result = await engine.RetargetAsync(new FilePathWrapper(workspace.PathOf(ShapesFileName)), "Old", null, null, null, true, cancellationToken: CancellationToken.None);

        var disposition = result.Forwarders.Single();
        Assert.That(disposition.Kind, Is.EqualTo(ForwarderDispositionKind.KeptContractMember));
        Assert.That(disposition.RemainingReferences, Is.EqualTo(0));
    }

    [Test]
    public async Task DeriveInitializers_InterfaceAndFakeCalls_NoHolderNotSupportedRows()
    {
        var source = TwoInterfaceSource(UnrelatedFields + "\n    private readonly IHealth _health = new Old();", UnrelatedCalls + "\n        _health.M(3);");
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));
        var engine = TestEngines.ForwarderRetargetEngine(workspace.Manager);

        var result = await engine.RetargetAsync(new FilePathWrapper(workspace.PathOf(ShapesFileName)), "Old", null, null, null, false, deriveInitializers: true, cancellationToken: CancellationToken.None);

        Assert.That(result.IntroducedFields, Is.Empty);
        Assert.That(result.Unresolved.Single().Reason, Is.EqualTo(RetargetRefusalReason.ReceiverNotOldClass));
    }

    [TestCase("((Old)_boxed)")]
    [TestCase("(_boxed as Old)!")]
    [TestCase("(((Old)_boxed!))")]
    public async Task WrappedReceiver_WithFixup_Rewritten(string receiver)
    {
        var source = ShapesSource(
            "private readonly object _boxed = new Old();\n            private readonly Target _current = new Target();",
            "public void Run() { " + receiver + ".M(1); }");
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));
        var fixups = new Dictionary<string, string> { ["*"] = "_current" };

        var result = await RetargetOldAsync(workspace, ShapesFileName, fixups);

        Assert.That(result.Retargeted.Single().NewText, Is.EqualTo("_current"));
        var text = ChangedTextOf(result, ShapesFileName, workspace);
        Assert.That(text, Does.Contain("{ _current.M(1); }"));
        Assert.That(text, Does.Not.Contain(receiver));
    }

    [Test]
    public async Task CastReceiver_WithoutFixup_RefusedEvenWithLoneCandidate()
    {
        var source = ShapesSource(
            "private readonly object _boxed = new Old();\n            private readonly Target _current = new Target();",
            "public void Run() { ((Old)_boxed).M(1); }");
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));
        var original = workspace.ReadText(ShapesFileName);

        var result = await RetargetOldAsync(workspace, ShapesFileName, null);

        Assert.That(result.Retargeted, Is.Empty);
        var unresolved = result.Unresolved.Single();
        Assert.That(unresolved.Reason, Is.EqualTo(RetargetRefusalReason.ReceiverNeedsFixup));
        Assert.That(unresolved.IgnoredFixupKey, Is.Null);
        Assert.That(ChangedTextOf(result, ShapesFileName, workspace), Is.EqualTo(original));
    }

    [TestCase("Create()")]
    [TestCase("((Old)Create())")]
    [TestCase("_many[0]")]
    public async Task SideEffectingReceiver_WithFixup_RefusedWithIgnoredKey(string receiver)
    {
        var source = ShapesSource(
            "private readonly Target _current = new Target();\n            private readonly Old[] _many = new Old[1];",
            "public void Run() { " + receiver + ".M(1); } private static Old Create() => new Old();");
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));
        var original = workspace.ReadText(ShapesFileName);
        var fixups = new Dictionary<string, string> { ["*"] = "_current" };

        var result = await RetargetOldAsync(workspace, ShapesFileName, fixups);

        Assert.That(result.Retargeted, Is.Empty);
        var unresolved = result.Unresolved.Single();
        Assert.That(unresolved.Reason, Is.EqualTo(RetargetRefusalReason.NonSimpleReceiver));
        Assert.That(unresolved.IgnoredFixupKey, Is.EqualTo("*"));
        Assert.That(ChangedTextOf(result, ShapesFileName, workspace), Is.EqualTo(original));
    }

    // Old.M is an instance forwarder over a static target, so a retarget replaces the whole receiver.
    private static string StaticTargetSource(string receiver) =>
        $$"""
        using System.Threading.Tasks;

        namespace Shapes;

        public static class Target
        {
            public static void M(int x)
            {
            }
        }

        public class Old
        {
            public Old Child = null!;

            [System.Obsolete("Use Target.M")] public void M(int x) => Target.M(x);
        }

        public class Caller
        {
            private readonly Old _old = new Old();
            private readonly Old[] _many = new Old[1];
            private int _next;

            public async Task Run()
            {
                {{receiver}}.M(1);
                await Task.CompletedTask;
            }

            private static Old Create() => new Old();

            private static Task<Old> CreateAsync() => Task.FromResult(new Old());

            private static int Index() => 0;

            public object[] Expose() => new object[] { _old, _many };
        }
        """;

    [TestCase("Create()")]
    [TestCase("new Old()")]
    [TestCase("((Old)new())")]
    [TestCase("new { Held = _old }.Held")]
    [TestCase("(await CreateAsync())")]
    [TestCase("Create().Child")]
    [TestCase("Create().Child.Child")]
    [TestCase("_many[Index()]")]
    [TestCase("((Old)Create())")]
    [TestCase("Create()!")]
    public async Task StaticTarget_ReceiverContainsCall_RefusedAndUntouched(string receiver)
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, StaticTargetSource(receiver)));
        var original = workspace.ReadText(ShapesFileName);

        var result = await RetargetOldAsync(workspace, ShapesFileName, null);

        Assert.That(result.Retargeted, Is.Empty);
        var unresolved = result.Unresolved.Single();
        Assert.That(unresolved.Reason, Is.EqualTo(RetargetRefusalReason.ReceiverHasSideEffect));
        Assert.That(unresolved.RelatedNames, Is.EqualTo(new[] { receiver }));
        Assert.That(unresolved.Line, Is.EqualTo(LineOf(StaticTargetSource(receiver), ".M(1);")));
        Assert.That(unresolved.FilePath, Is.EqualTo(workspace.PathOf(ShapesFileName)));
        Assert.That(ChangedTextOf(result, ShapesFileName, workspace), Is.EqualTo(original));
    }

    [TestCase("_old")]
    [TestCase("this._old")]
    [TestCase("_old.Child")]
    [TestCase("_many[0]")]
    [TestCase("((Old)_old)")]
    [TestCase("_many[nameof(_old).Length]")]
    public async Task StaticTarget_ReceiverWithoutCall_Retargeted(string receiver)
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, StaticTargetSource(receiver)));
        var original = workspace.ReadText(ShapesFileName);

        var result = await RetargetOldAsync(workspace, ShapesFileName, null);

        Assert.That(result.Unresolved, Is.Empty);
        Assert.That(ChangedTextOf(result, ShapesFileName, workspace), Is.EqualTo(original.Replace(receiver + ".M(1);", "Target.M(1);")));
    }

    // The instance-target path: a lone receiver candidate must not replace a receiver that runs a call.
    [TestCase("Create()")]
    [TestCase("new Old()")]
    public async Task InstanceTarget_ReceiverContainsCall_NotRewritten(string receiver)
    {
        var source = ShapesSource(
            "private readonly Target _current = new Target();",
            "public void Run() { " + receiver + ".M(1); } private static Old Create() => new Old(); public Old Expose() => _old;");
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));
        var original = workspace.ReadText(ShapesFileName);

        var result = await RetargetOldAsync(workspace, ShapesFileName, null);

        Assert.That(result.Retargeted, Is.Empty);
        Assert.That(result.Unresolved.Single().Reason, Is.EqualTo(RetargetRefusalReason.NonSimpleReceiver));
        Assert.That(ChangedTextOf(result, ShapesFileName, workspace), Is.EqualTo(original));
    }

    // Two holders of the old class (_old and _b) and one member of the new type: nothing says which holder _current belongs to.
    private static string TwoOldHoldersSource() => ShapesSource(
        "private readonly Old _b = new Old();\n            private readonly Target _current = new Target();\n            private readonly Unrelated _bService = new Unrelated();",
        // Both holders stay referenced after the rewrite, so the cleanup removes neither holder field.
        "public void Run() { _b.M(1); } public Old Expose() => _old; public Old ExposeOther() => _b;");

    [Test]
    public async Task TwoOldHolders_LoneCandidate_SiteUnresolvedAndUntouched()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, TwoOldHoldersSource()));
        var original = workspace.ReadText(ShapesFileName);

        var result = await RetargetOldAsync(workspace, ShapesFileName, null);

        Assert.That(result.Retargeted, Is.Empty);
        var unresolved = result.Unresolved.Single();
        Assert.That(unresolved.Reason, Is.EqualTo(RetargetRefusalReason.Ambiguous));
        Assert.That(ChangedTextOf(result, ShapesFileName, workspace), Is.EqualTo(original));
    }

    [Test]
    public async Task TwoOldHolders_LoneCandidate_FixupResolvesSite()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, TwoOldHoldersSource()));
        var original = workspace.ReadText(ShapesFileName);
        var fixups = new Dictionary<string, string> { ["*"] = "_bService" };

        var result = await RetargetOldAsync(workspace, ShapesFileName, fixups);

        Assert.That(result.Unresolved, Is.Empty);
        Assert.That(ChangedTextOf(result, ShapesFileName, workspace), Is.EqualTo(original.Replace("_b.M(1);", "_bService.M(1);")));
    }

    // Replacing the receiver with the target type would silently drop the write.
    [TestCase("_many[_next++]")]
    [TestCase("_many[--_next]")]
    [TestCase("_many[_next += 1]")]
    [TestCase("(_old.Child = _old)")]
    public async Task StaticTarget_ReceiverContainsWrite_RefusedAndUntouched(string receiver)
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, StaticTargetSource(receiver)));
        var original = workspace.ReadText(ShapesFileName);

        var result = await RetargetOldAsync(workspace, ShapesFileName, null);

        Assert.That(result.Retargeted, Is.Empty);
        var unresolved = result.Unresolved.Single();
        Assert.That(unresolved.Reason, Is.EqualTo(RetargetRefusalReason.ReceiverHasSideEffect));
        Assert.That(unresolved.RelatedNames, Is.EqualTo(new[] { receiver }));
        Assert.That(ChangedTextOf(result, ShapesFileName, workspace), Is.EqualTo(original));
    }

    private static Task<ForwarderRetargetResult> RetargetOldAsync(InMemoryWorkspace workspace, string fileName, Dictionary<string, string>? callSiteFixups)
    {
        var engine = TestEngines.ForwarderRetargetEngine(workspace.Manager);
        return engine.RetargetAsync(new FilePathWrapper(workspace.PathOf(fileName)), "Old", null, callSiteFixups, null, false, cancellationToken: CancellationToken.None);
    }

    // The changed document text, or the workspace text when the engine left the document untouched (it may omit it).
    private static string ChangedTextOf(ForwarderRetargetResult result, string fileName, InMemoryWorkspace workspace)
    {
        var path = workspace.PathOf(fileName);
        var matches = result.Changes
            .Where(pair => string.Equals(pair.Key.Absolute, path, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value)
            .ToList();
        return matches.Count == 0 ? workspace.ReadText(fileName) : matches.Single();
    }

    // 1-based line of the first occurrence of marker, counted the way the engine counts the referenced name's line.
    private static int LineOf(string source, string marker)
    {
        var index = source.IndexOf(marker, StringComparison.Ordinal);
        Assert.That(index, Is.GreaterThanOrEqualTo(0), $"Marker '{marker}' must occur in the source.");
        return source.Take(index).Count(c => c == '\n') + 1;
    }
}
