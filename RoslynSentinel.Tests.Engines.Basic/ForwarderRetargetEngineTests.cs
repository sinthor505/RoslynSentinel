using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.CopyAndObsolete;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using System.Threading;

namespace RoslynSentinel.Tests.Engines.Basic;

// Pins ForwarderRetargetEngine.RetargetAsync at the whole-engine level: the shape of the BasicRefactoringEngine forwarder
// (a this-field receiver with a field-held caller), and the contract that the engine returns the changed texts without
// writing them to the workspace.
[TestFixture]
public class ForwarderRetargetEngineTests
{
    private const string ShapesFileName = "Shapes.cs";

    // OldBasicEngine forwards ChangeSignatureAsync to a SignatureEditEngine held in a this-field. Caller holds an
    // OldBasicEngine in a field assigned in Setup, so the retarget must introduce a SignatureEditEngine field and the
    // old holder field goes once nothing reads it.
    private const string BasicEngineSource = """
        using System.Threading.Tasks;

        namespace Shapes;

        public class R
        {
        }

        public class SignatureEditEngine
        {
            public SignatureEditEngine(string name, int size)
            {
            }

            public Task<R> ChangeSignatureAsync(string a, int b) => Task.FromResult(new R());
        }

        public class OldBasicEngine
        {
            private readonly SignatureEditEngine _signatureEditEngine;

            public OldBasicEngine(string name, int size)
            {
                _signatureEditEngine = new SignatureEditEngine(name, size);
            }

            public Task<R> ChangeSignatureAsync(string a, int b) => this._signatureEditEngine.ChangeSignatureAsync(a, b);
        }

        public class Caller
        {
            private OldBasicEngine _engine = null!;

            public void Setup()
            {
                _engine = new OldBasicEngine("n", 2);
            }

            public void Run()
            {
                _engine.ChangeSignatureAsync("x", 1);
            }
        }
        """;

    private const string ForwarderSource = """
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

    private static Task<ForwarderRetargetResult> RetargetAsync(InMemoryWorkspace workspace, string className, IReadOnlyDictionary<string, string>? templates)
    {
        var engine = TestEngines.ForwarderRetargetEngine(workspace.Manager);
        return engine.RetargetAsync(new FilePathWrapper(workspace.PathOf(ShapesFileName)), className, null, null, templates, false, CancellationToken.None);
    }

    [Test]
    public async Task BasicRefactoringEngineShape_FieldHeldCallers_RetargetedToSignatureEditEngine()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, BasicEngineSource));
        var templates = new Dictionary<string, string> { ["SignatureEditEngine"] = "new SignatureEditEngine({arg1}, {arg2})" };

        var result = await RetargetAsync(workspace, "OldBasicEngine", templates);

        Assert.That(result.Retargeted.Count, Is.EqualTo(1));
        Assert.That(result.IntroducedFields.Count, Is.EqualTo(1));
        Assert.That(result.RemovedHolderFields.Count, Is.EqualTo(1));
        Assert.That(result.RemovedHolderFields[0].FieldName, Is.EqualTo("_engine"));
    }

    [Test]
    public async Task Retarget_ReturnsChangedTexts_WritesNothing()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, ForwarderSource));
        var original = workspace.ReadText(ShapesFileName);
        var path = workspace.PathOf(ShapesFileName);

        var result = await RetargetAsync(workspace, "Old", null);

        var matches = result.Changes
            .Where(pair => string.Equals(pair.Key.Absolute, path, StringComparison.OrdinalIgnoreCase))
            .ToList();
        Assert.That(matches, Has.Count.EqualTo(1));
        Assert.That(matches[0].Value, Is.Not.EqualTo(original));
        Assert.That(matches[0].Value, Does.Contain("_current.M(1);"));
        Assert.That(workspace.ReadText(ShapesFileName), Is.EqualTo(original));
    }

    // A nested class with the same name as a top-level one makes the class name ambiguous; the engine refuses instead of picking the first.
    private const string SameNamedNestedSource = """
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

        public class Holder
        {
            public class Old
            {
                public void N()
                {
                }
            }
        }
        """;

    private const string PartialSource = """
        namespace Shapes;

        public class Target
        {
            public void M(int x)
            {
            }
        }

        public partial class Old
        {
            private readonly Target _target = new Target();

            [System.Obsolete("Use Target.M")] public void M(int x) => _target.M(x);
        }

        public partial class Old
        {
            public void N()
            {
            }
        }
        """;

    [Test]
    public async Task Retarget_SameNamedNestedClass_RefusesAsAmbiguous()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, SameNamedNestedSource));

        var ex = await Assert.ThrowsAsync<AmbiguousTargetException>(() => RetargetAsync(workspace, "Old", null));

        Assert.That(ex!.Message, Does.Contain("Class 'Old' matches 2 declarations"));
    }

    [Test]
    public async Task Cleanup_SameNamedNestedClass_RefusesAsAmbiguous()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, SameNamedNestedSource));
        var solution = await ((IWorkspaceReader)workspace.Manager).GetSolutionAsync(ReadSource.Committed, CancellationToken.None);

        await Assert.ThrowsAsync<AmbiguousTargetException>(() => ForwarderCleanup.RunAsync(solution, workspace.Manager, new FilePathWrapper(workspace.PathOf(ShapesFileName)), "Old", null, [], false, CancellationToken.None));
    }

    [Test]
    public async Task Retarget_PartialClass_IsNotAmbiguousButIneligible()
    {
        using var workspace = InMemoryWorkspace.Create((ShapesFileName, PartialSource));

        await Assert.ThrowsAsync<TargetIneligibleException>(() => RetargetAsync(workspace, "Old", null));
    }
}
