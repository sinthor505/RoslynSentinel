using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.CopyAndObsolete;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using System.Threading;

namespace RoslynSentinel.Tests.Engines.Basic;

// Pins how ForwarderShapeReader reads forwarders through ForwarderRetargetEngine.RetargetAsync: which methods are detected
// (Forwarders dispositions: ForwarderName, TargetType) and which are refused (RefusedMembers). No call sites exist, so
// nothing is retargeted and every forwarder is kept (removeForwarders false). Assertions read typed fields only.
[TestFixture]
public class ForwarderDetectionTests
{
    private const string FileName = "Shapes.cs";

    [Test]
    public async Task ThisPrefixedForwarder_TargetParsedFromBody()
    {
        const string source = """
            namespace Shapes;

            public class Target
            {
                public void M(int x)
                {
                }
            }

            public class Old
            {
                private readonly Target _f = new Target();

                public void M(int x) => this._f.M(x);
            }
            """;

        var result = await DetectAsync(source, null);

        var forwarder = result.Forwarders.Single();
        Assert.That(forwarder.ForwarderName, Is.EqualTo("M"));
        Assert.That(forwarder.TargetType, Is.EqualTo("Target"));
    }

    [Test]
    public async Task TypeQualifiedStaticForwarder_TargetParsedFromBody()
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
                public static void M(int x) => global::Shapes.Target.M(x);
            }
            """;

        var result = await DetectAsync(source, null);

        var forwarder = result.Forwarders.Single();
        Assert.That(forwarder.ForwarderName, Is.EqualTo("M"));
        Assert.That(forwarder.TargetType, Is.EqualTo("Target"));
    }

    [Test]
    public async Task DetectionRules_BodyOnlyForwarder_Detected()
    {
        const string source = """
            namespace Shapes;

            public class Target
            {
                public void M(int x)
                {
                }
            }

            public class Old
            {
                private readonly Target _f = new Target();

                public void M(int x) => _f.M(x);
            }
            """;

        var result = await DetectAsync(source, null);

        var forwarder = result.Forwarders.Single();
        Assert.That(forwarder.ForwarderName, Is.EqualTo("M"));
        Assert.That(forwarder.TargetType, Is.EqualTo("Target"));
        Assert.That(forwarder.Kind, Is.EqualTo(ForwarderDispositionKind.KeptRemovalNotRequested));
        Assert.That(result.RefusedMembers, Is.Empty);
    }

    [Test]
    public async Task DetectionRules_ObsoleteWithDiagnosticId_NonDelegating_Refused()
    {
        const string source = """
            namespace Shapes;

            public class Target
            {
                public void M(int x)
                {
                }
            }

            public class Old
            {
                private readonly Target _f = new Target();

                public void M(int x) => _f.M(x);

                [System.Obsolete("Legacy", DiagnosticId = "RSDEPRECATED")]
                public void Legacy()
                {
                }
            }
            """;

        var result = await DetectAsync(source, null);

        Assert.That(result.Forwarders.Select(f => f.ForwarderName), Is.EquivalentTo(new[] { "M" }));
        Assert.That(result.RefusedMembers, Is.EquivalentTo(new[] { ForwarderRefusal.Describe("Legacy", ForwarderRefusal.NotForwarderShape) }));
    }

    [Test]
    public async Task DetectionRules_ObsoletePlainMessage_NonDelegating_Refused()
    {
        const string source = """
            namespace Shapes;

            public class Target
            {
                public void M(int x)
                {
                }
            }

            public class Old
            {
                private readonly Target _f = new Target();

                public void M(int x) => _f.M(x);

                [System.Obsolete("Gone")]
                public void Plain()
                {
                }
            }
            """;

        var result = await DetectAsync(source, null);

        Assert.That(result.Forwarders.Select(f => f.ForwarderName), Is.EquivalentTo(new[] { "M" }));
        Assert.That(result.RefusedMembers, Is.EquivalentTo(new[] { ForwarderRefusal.Describe("Plain", ForwarderRefusal.NotForwarderShape) }));
    }

    [Test]
    public async Task DetectionRules_NeitherDelegatingNorObsolete_NotListed()
    {
        const string source = """
            namespace Shapes;

            public class Target
            {
                public void M(int x)
                {
                }
            }

            public class Old
            {
                private readonly Target _f = new Target();

                public void M(int x) => _f.M(x);

                public void Helper()
                {
                }
            }
            """;

        var result = await DetectAsync(source, null);

        Assert.That(result.Forwarders.Select(f => f.ForwarderName), Is.EquivalentTo(new[] { "M" }));
        Assert.That(result.RefusedMembers, Is.Empty);
    }

    [Test]
    public async Task DetectionRules_NamedNonForwarder_Refused()
    {
        const string source = """
            namespace Shapes;

            public class Target
            {
                public void M(int x)
                {
                }
            }

            public class Old
            {
                private readonly Target _f = new Target();

                public void M(int x) => _f.M(x);

                public void Helper()
                {
                }
            }
            """;

        var result = await DetectAsync(source, new[] { "M", "Helper" });

        Assert.That(result.Forwarders.Select(f => f.ForwarderName), Is.EquivalentTo(new[] { "M" }));
        Assert.That(result.RefusedMembers, Is.EquivalentTo(new[] { ForwarderRefusal.Describe("Helper", ForwarderRefusal.NotForwarderShape) }));
    }

    [Test]
    public async Task NamedProperty_RefusedWithPropertyCause()
    {
        var result = await DetectAsync(PropertyAndFieldSource, new[] { "M", "Name" });

        Assert.That(result.Forwarders.Select(f => f.ForwarderName), Is.EquivalentTo(new[] { "M" }));
        Assert.That(result.RefusedMembers, Is.EquivalentTo(new[] { ForwarderRefusal.Describe("Name", ForwarderRefusal.Property) }));
    }

    [Test]
    public async Task NamedField_RefusedWithNonMethodCause()
    {
        var result = await DetectAsync(PropertyAndFieldSource, new[] { "M", "_f" });

        Assert.That(result.RefusedMembers, Is.EquivalentTo(new[] { ForwarderRefusal.Describe("_f", ForwarderRefusal.NonMethod("field")) }));
    }

    [Test]
    public async Task NamedNonMember_RefusedWithNotAMemberCause()
    {
        var result = await DetectAsync(PropertyAndFieldSource, new[] { "M", "Missing" });

        Assert.That(result.RefusedMembers, Is.EquivalentTo(new[] { ForwarderRefusal.Describe("Missing", ForwarderRefusal.NotAMember("Old", new[] { "M" })) }));
    }

    [Test]
    public async Task NamedMethodWithNoMatchingOverload_RefusedWithOverloadCause()
    {
        var result = await DetectAsync(PropertyAndFieldSource, new[] { "M", "M(string)" });

        Assert.That(result.RefusedMembers, Is.EquivalentTo(new[] { ForwarderRefusal.Describe("M(string)", ForwarderRefusal.NoOverloadMatches("M")) }));
    }

    [Test]
    public async Task OnlyPropertyNamed_ThrowsTargetIneligible()
    {
        // The refusal text is not asserted: the exception type is the contract; the per-member cause is pinned by NamedProperty_RefusedWithPropertyCause.
        await Assert.ThrowsAsync<RoslynSentinel.Common.ErrorVocabulary.TargetIneligibleException>(async () => await DetectAsync(PropertyAndFieldSource, new[] { "Name" }));
    }

    [Test]
    public async Task OmittedMemberNames_IgnoresProperties()
    {
        var result = await DetectAsync(PropertyAndFieldSource, null);

        Assert.That(result.Forwarders.Select(f => f.ForwarderName), Is.EquivalentTo(new[] { "M" }));
        Assert.That(result.RefusedMembers, Is.Empty);
    }

    private const string PropertyAndFieldSource = """
        namespace Shapes;

        public class Target
        {
            public void M(int x)
            {
            }
        }

        public class Old
        {
            private readonly Target _f = new Target();

            public string Name { get; set; } = "";

            public void M(int x) => _f.M(x);
        }
        """;

    [Test]
    public async Task DetectionRules_BareNameCoversAllOverloads()
    {
        const string source = """
            namespace Shapes;

            public class Target
            {
                public void Save(int x)
                {
                }
            }

            public class Other
            {
                public void Save(string s)
                {
                }
            }

            public class Old
            {
                private readonly Target _a = new Target();
                private readonly Other _b = new Other();

                public void Save(int x) => _a.Save(x);

                public void Save(string s) => _b.Save(s);
            }
            """;

        var result = await DetectAsync(source, new[] { "Save" });

        Assert.That(result.Forwarders.Select(f => f.ForwarderName), Is.EquivalentTo(new[] { "Save(int)", "Save(string)" }));
        Assert.That(result.RefusedMembers, Is.Empty);
    }

    [Test]
    public async Task DetectionRules_ParameterListNarrowsToOneOverload()
    {
        const string source = """
            namespace Shapes;

            public class Target
            {
                public void Save(int x)
                {
                }
            }

            public class Other
            {
                public void Save(string s)
                {
                }
            }

            public class Old
            {
                private readonly Target _a = new Target();
                private readonly Other _b = new Other();

                public void Save(int x) => _a.Save(x);

                public void Save(string s) => _b.Save(s);
            }
            """;

        var result = await DetectAsync(source, new[] { "Save(int)" });

        var forwarder = result.Forwarders.Single();
        Assert.That(forwarder.ForwarderName, Is.EqualTo("Save(int)"));
        Assert.That(forwarder.TargetType, Is.EqualTo("Target"));
        Assert.That(result.RefusedMembers, Is.Empty);
    }

    [Test]
    public async Task DetectionRules_OverloadsResolvePerOverloadTarget()
    {
        const string source = """
            namespace Shapes;

            public class Target
            {
                public void Save(int x)
                {
                }
            }

            public class Other
            {
                public void Save(string s)
                {
                }
            }

            public class Old
            {
                private readonly Target _a = new Target();
                private readonly Other _b = new Other();

                public void Save(int x) => _a.Save(x);

                public void Save(string s) => _b.Save(s);
            }
            """;

        var result = await DetectAsync(source, null);

        Assert.That(result.Forwarders.Count, Is.EqualTo(2));
        var targetByName = result.Forwarders.ToDictionary(f => f.ForwarderName, f => f.TargetType);
        Assert.That(targetByName["Save(int)"], Is.EqualTo("Target"));
        Assert.That(targetByName["Save(string)"], Is.EqualTo("Other"));
    }

    [Test]
    public async Task DetectionRules_AsyncDelegation_NotForwarder()
    {
        const string source = """
            using System.Threading.Tasks;

            namespace Shapes;

            public class Target
            {
                public void M(int x)
                {
                }

                public Task Post(int x) => Task.CompletedTask;
            }

            public class Old
            {
                private readonly Target _f = new Target();

                public void M(int x) => _f.M(x);

                public async Task Post(int x) => await _f.Post(x);
            }
            """;

        var result = await DetectAsync(source, null);

        Assert.That(result.Forwarders.Select(f => f.ForwarderName), Is.EquivalentTo(new[] { "M" }));
        Assert.That(result.RefusedMembers, Is.Empty);
    }

    [Test]
    public async Task DetectionRules_GenericForwarder_Detected()
    {
        const string source = """
            namespace Shapes;

            public class Target
            {
                public void M<T>(T value)
                {
                }
            }

            public class Old
            {
                private readonly Target _f = new Target();

                public void M<T>(T value) => _f.M(value);
            }
            """;

        var result = await DetectAsync(source, null);

        var forwarder = result.Forwarders.Single();
        Assert.That(forwarder.ForwarderName, Is.EqualTo("M"));
        Assert.That(forwarder.TargetType, Is.EqualTo("Target"));
    }

    private static async Task<ForwarderRetargetResult> DetectAsync(string source, IReadOnlyList<string>? memberNames)
    {
        using var workspace = InMemoryWorkspace.Create((FileName, source));
        var engine = TestEngines.ForwarderRetargetEngine(workspace.Manager);
        return await engine.RetargetAsync(new FilePathWrapper(workspace.PathOf(FileName)), "Old", memberNames, null, null, false, cancellationToken: CancellationToken.None);
    }
}
