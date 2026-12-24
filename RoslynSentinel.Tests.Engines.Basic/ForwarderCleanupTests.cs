using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using System.Threading;

namespace RoslynSentinel.Tests.Engines.Basic;

// Pins the cleanup that runs after ForwarderRetargetEngine.RetargetAsync: the ForwarderDispositionKind and the remaining
// reference count of each forwarder, and the [System.Obsolete] marker added to kept forwarders. The engine does not apply
// changes, so the assertions read the new document text from result.Changes and the typed result fields.
[TestFixture]
public class ForwarderCleanupTests
{
    private const string ShapesFileName = "Shapes.cs";

    // Zero: its only caller is retargeted, so no reference remains. Over(int): same, per overload.
    // Over(string): a non-simple receiver call remains. Unresolved: a non-simple receiver call remains.
    // CrefOnly: only a doc-comment cref remains. NameOf: a nameof use remains. Group: a method group use remains.
    private const string MixedSource = """
        namespace Shapes;

        public class Target
        {
            public void Zero(int x)
            {
            }

            public void Unresolved(int x)
            {
            }

            public void CrefOnly(int x)
            {
            }

            public void NameOf(int x)
            {
            }

            public void Group(int x)
            {
            }

            public void Over(int x)
            {
            }

            public void Over(string s)
            {
            }
        }

        public class Old
        {
            private readonly Target _target = new Target();

            [System.Obsolete("Use Target.Zero")] public void Zero(int x) => _target.Zero(x);

            public void Unresolved(int x) => _target.Unresolved(x);

            public void CrefOnly(int x) => _target.CrefOnly(x);

            public void NameOf(int x) => _target.NameOf(x);

            public void Group(int x) => _target.Group(x);

            public void Over(int x) => _target.Over(x);

            public void Over(string s) => _target.Over(s);
        }

        public class Caller
        {
            private readonly Old _old = new Old();
            private readonly Target _current = new Target();

            /// <summary>See <see cref="Old.CrefOnly(int)"/>.</summary>
            public void Run()
            {
                _old.Zero(1);
                _old.Over(1);
                Create().Unresolved(1);
                Create().Over("b");
                var name = nameof(_old.NameOf);
                Action<int> action = _old.Group;
            }

            private static Old Create() => new Old();
        }
        """;

    private static Task<ForwarderRetargetResult> RetargetAsync(InMemoryWorkspace workspace, bool removeForwarders)
    {
        var engine = TestEngines.ForwarderRetargetEngine(workspace.Manager);
        return engine.RetargetAsync(new FilePathWrapper(workspace.PathOf(ShapesFileName)), "Old", null, null, null, removeForwarders, cancellationToken: CancellationToken.None);
    }

    private static void AssertDisposition(ForwarderRetargetResult result, string forwarderName, ForwarderDispositionKind kind, int remaining)
    {
        var disposition = result.Forwarders.Single(f => f.ForwarderName == forwarderName);
        Assert.That(disposition.Kind, Is.EqualTo(kind), forwarderName);
        Assert.That(disposition.RemainingReferences, Is.EqualTo(remaining), forwarderName);
    }

    // The changed Shapes.cs text, or the workspace text when the engine left the document untouched (it may omit it).
    private static string ChangedTextOf(ForwarderRetargetResult result, InMemoryWorkspace workspace)
    {
        var path = workspace.PathOf(ShapesFileName);
        var matches = result.Changes
            .Where(pair => string.Equals(pair.Key.Absolute, path, StringComparison.OrdinalIgnoreCase))
            .Select(pair => pair.Value)
            .ToList();
        return matches.Count == 0 ? workspace.ReadText(ShapesFileName) : matches.Single();
    }

    private static int CountOf(string text, string needle) => text.Split(needle, StringSplitOptions.None).Length - 1;

    [Test]
    public async Task RemoveForwarders_ZeroReferencesRemoved_OthersKept()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, MixedSource));

        var result = await RetargetAsync(workspace, removeForwarders: true);

        Assert.That(result.Forwarders.Count, Is.EqualTo(7));
        AssertDisposition(result, "Zero", ForwarderDispositionKind.Removed, 0);
        AssertDisposition(result, "Over(int)", ForwarderDispositionKind.Removed, 0);
        AssertDisposition(result, "Over(string)", ForwarderDispositionKind.KeptUnresolvedCallers, 1);
        AssertDisposition(result, "Unresolved", ForwarderDispositionKind.KeptUnresolvedCallers, 1);
        AssertDisposition(result, "CrefOnly", ForwarderDispositionKind.KeptReferencesRemain, 1);
        AssertDisposition(result, "NameOf", ForwarderDispositionKind.KeptUnresolvedCallers, 1);
        AssertDisposition(result, "Group", ForwarderDispositionKind.KeptUnresolvedCallers, 1);
    }

    [Test]
    public async Task RemoveForwarders_False_ZeroReferencesGivesKeptRemovalNotRequested()
    {
        const string source = """
            namespace Shapes;

            public class Target
            {
                public void Zero(int x)
                {
                }
            }

            public class Old
            {
                private readonly Target _target = new Target();

                public void Zero(int x) => _target.Zero(x);
            }

            public class Caller
            {
                private readonly Old _old = new Old();
                private readonly Target _current = new Target();

                public void Run()
                {
                    _old.Zero(1);
                }
            }
            """;
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));

        var result = await RetargetAsync(workspace, removeForwarders: false);

        Assert.That(result.Forwarders.Count, Is.EqualTo(1));
        AssertDisposition(result, "Zero", ForwarderDispositionKind.KeptRemovalNotRequested, 0);
    }

    [Test]
    public async Task KeptForwarderWithoutObsolete_GainsObsolete()
    {
        const string source = """
            namespace Shapes;

            public class Target
            {
                public void Kept(int x)
                {
                }
            }

            public class Old
            {
                private readonly Target _target = new Target();

                public void Kept(int x) => _target.Kept(x);
            }

            public class Caller
            {
                public void Run()
                {
                    Create().Kept(1);
                }

                private static Old Create() => new Old();
            }
            """;
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));

        var result = await RetargetAsync(workspace, removeForwarders: true);

        var disposition = result.Forwarders.Single();
        Assert.That(disposition.Kind, Is.EqualTo(ForwarderDispositionKind.KeptUnresolvedCallers));
        Assert.That(disposition.ObsoleteAdded, Is.True);
        var text = ChangedTextOf(result, workspace);
        Assert.That(CountOf(text, "Obsolete"), Is.EqualTo(1));
        Assert.That(text, Does.Contain("Use Target.Kept"));
    }

    [Test]
    public async Task KeptForwarderWithObsolete_KeepsSingleAttribute()
    {
        const string source = """
            namespace Shapes;

            public class Target
            {
                public void Pre(int x)
                {
                }
            }

            public class Old
            {
                private readonly Target _target = new Target();

                [System.Obsolete("Use Target.Pre")] public void Pre(int x) => _target.Pre(x);
            }

            public class Caller
            {
                public void Run()
                {
                    Create().Pre(1);
                }

                private static Old Create() => new Old();
            }
            """;
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));

        var result = await RetargetAsync(workspace, removeForwarders: true);

        var disposition = result.Forwarders.Single();
        Assert.That(disposition.Kind, Is.EqualTo(ForwarderDispositionKind.KeptUnresolvedCallers));
        Assert.That(disposition.ObsoleteAdded, Is.False);
        Assert.That(CountOf(ChangedTextOf(result, workspace), "Obsolete"), Is.EqualTo(1));
    }

    [Test]
    public async Task RemoveOldHolderField_FactoryInvocationInitializer_Removed()
    {
        const string source = """
            namespace Shapes;

            public class Target
            {
                public Target(int a)
                {
                }

                public void M(int x)
                {
                }
            }

            public class Old
            {
                private readonly Target _target = new Target(0);

                public Old(int a)
                {
                }

                [System.Obsolete("Use Target.M")] public void M(int x) => _target.M(x);
            }

            public static class Factory
            {
                public static Old CreateOld(int a) => new Old(a);
            }

            public class Caller
            {
                private Old _old = null!;

                public void Setup()
                {
                    _old = Factory.CreateOld(1);
                }

                public void Run()
                {
                    _old.M(1);
                }
            }
            """;
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));
        var templates = new Dictionary<string, string> { ["Target"] = "new Target({arg1})" };
        var engine = TestEngines.ForwarderRetargetEngine(workspace.Manager);

        var result = await engine.RetargetAsync(new FilePathWrapper(workspace.PathOf(ShapesFileName)), "Old", null, null, templates, false, cancellationToken: CancellationToken.None);

        Assert.That(result.RemovedHolderFields.Count, Is.EqualTo(1));
        Assert.That(result.RemovedHolderFields[0].FieldName, Is.EqualTo("_old"));
        Assert.That(ChangedTextOf(result, workspace), Does.Not.Contain("_old"));
    }

    // Nothing calls any forwarder, but each one is required by a contract: removing it would break the build.
    [TestCase("Ping", false)]
    [TestCase("Pong", true)]
    [TestCase("Explicit", true)]
    [TestCase("ForDerived", true)]
    [TestCase("Overridden", true)]
    public async Task RemoveForwarders_ContractForwarderWithNoReferences_IsKept(string memberName, bool obsoleteAdded)
    {
        const string source = """
            namespace Shapes;

            public class Target
            {
                public void Ping(int x)
                {
                }

                public void Pong(int x)
                {
                }

                public void Explicit(int x)
                {
                }

                public void ForDerived(int x)
                {
                }

                public void Overridden(int x)
                {
                }
            }

            public abstract class OldBase
            {
                public abstract void Ping(int x);
            }

            public interface IPong
            {
                void Pong(int x);
            }

            public interface IExplicit
            {
                void Explicit(int x);
            }

            public interface IForDerived
            {
                void ForDerived(int x);
            }

            public class Old : OldBase, IPong, IExplicit
            {
                private readonly Target _target = new Target();

                public override void Ping(int x) => _target.Ping(x);

                public void Pong(int x) => _target.Pong(x);

                void IExplicit.Explicit(int x) => _target.Explicit(x);

                public void ForDerived(int x) => _target.ForDerived(x);

                public virtual void Overridden(int x) => _target.Overridden(x);
            }

            public class Derived : Old, IForDerived
            {
                public override void Overridden(int x)
                {
                }
            }
            """;
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));

        var result = await RetargetAsync(workspace, removeForwarders: true);

        var disposition = result.Forwarders.Single(f => f.ForwarderName.EndsWith(memberName, StringComparison.Ordinal));
        Assert.That(disposition.Kind, Is.EqualTo(ForwarderDispositionKind.KeptContractMember));
        Assert.That(disposition.ObsoleteAdded, Is.EqualTo(obsoleteAdded));
        Assert.That(ChangedTextOf(result, workspace), Does.Contain("_target." + memberName + "(x)"));
    }

    // Kept forwarders get [Obsolete] naming the one non-private property that exposes the target, else the target type.
    [TestCase("internal Target Engine => _target;", "Use Engine.M")]
    [TestCase("public ITarget Engine => _target;", "Use Engine.M")]
    [TestCase("private Target Engine => _target;", "Use Target.M")]
    [TestCase("public Target Engine => _target; public ITarget Other => _target;", "Use Target.M")]
    [TestCase("public static Target Shared { get; } = new Target();", "Use Shared.M")]
    public async Task ObsoleteMessage_NamesTheSingleExposingProperty(string properties, string message)
    {
        var source = $$"""
        namespace Shapes;

        public interface ITarget
        {
            void M(int x);
        }

        public class Target : ITarget
        {
            public void M(int x)
            {
            }
        }

        public class Old
        {
            private readonly Target _target = new Target();

            {{properties}}

            public void M(int x) => _target.M(x);
        }
        """;
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, source));

        var result = await RetargetAsync(workspace, removeForwarders: false);

        Assert.That(ChangedTextOf(result, workspace), Does.Contain("Obsolete(\"" + message + "\")"));
        Assert.That(result.Forwarders.Single().TargetType, Is.EqualTo("Target"));
    }
}
