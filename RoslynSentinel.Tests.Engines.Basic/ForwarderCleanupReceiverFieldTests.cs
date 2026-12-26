using Microsoft.CodeAnalysis;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.CopyAndObsolete;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Basic;

// The receiver field of a removed forwarder: dropped with its constructor assignments only when it is private and every assigned value
// is a constructor parameter or a 'new' expression (ForwarderCleanup.RunAsync with removeForwarders). The result must still compile.
[TestFixture]
public class ForwarderCleanupReceiverFieldTests
{
    private const string FileName = "Shapes.cs";

    private static async Task<CleanupResult> CleanAsync(InMemoryWorkspace workspace)
    {
        var solution = await workspace.Manager.GetSolutionAsync(ReadSource.Committed, CancellationToken.None);
        return await ForwarderCleanup.RunAsync(solution, workspace.Manager, new FilePathWrapper(workspace.PathOf(FileName)), "Old", null, [], true, CancellationToken.None);
    }

    private static string Source(string oldClassBody, string modifiers = "public class") => $$"""
        namespace Shapes;

        public class Target
        {
            public void M()
            {
            }

            public static Target Make() => new Target();
        }

        {{modifiers}} Old
        {
        {{oldClassBody}}
        }
        """;

    private static async Task<string> TextAsync(CleanupResult result)
    {
        var document = result.Solution.Projects.SelectMany(p => p.Documents).Single(d => d.Name == FileName);
        var compilation = await document.Project.GetCompilationAsync();
        Assert.That(compilation!.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error), Is.Empty);
        return (await document.GetTextAsync()).ToString();
    }

    [Test]
    public async Task ParameterValue_FieldAndAssignmentRemoved_ParameterReportedUnused()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Source("""
                private readonly Target _target;

                public Old(Target target)
                {
                    _target = target;
                }

                public void M() => _target.M();
            """)));

        var result = await CleanAsync(workspace);

        Assert.That(await TextAsync(result), Does.Not.Contain("_target").And.Contain("public Old(Target target)"));
        Assert.That(result.RemovedReceiverFields.Select(f => f.FieldName), Is.EqualTo(new[] { "_target" }));
        Assert.That(result.RemovedReceiverFields[0].UnusedConstructorParameters, Is.EqualTo(new[] { "Old(Target): target" }));
    }

    [Test]
    public async Task ParameterStillReadElsewhere_IsNotReportedUnused()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Source("""
                private readonly Target _target;

                public Old(Target target)
                {
                    _target = target;
                    target.M();
                }

                public void M() => _target.M();
            """)));

        var result = await CleanAsync(workspace);

        Assert.That(await TextAsync(result), Does.Not.Contain("_target"));
        Assert.That(result.RemovedReceiverFields[0].UnusedConstructorParameters, Is.Null);
    }

    [Test]
    public async Task NewValue_FieldRemoved()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Source("""
                private Target _target;

                public Old()
                {
                    this._target = new Target();
                }

                public void M() => _target.M();
            """)));

        var result = await CleanAsync(workspace);

        Assert.That(await TextAsync(result), Does.Not.Contain("_target"));
        Assert.That(result.RemovedReceiverFields, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task OtherValue_FieldKept()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Source("""
                private readonly Target _target;

                public Old()
                {
                    _target = Target.Make();
                }

                public void M() => _target.M();
            """)));

        var result = await CleanAsync(workspace);

        Assert.That(await TextAsync(result), Does.Contain("_target = Target.Make();"));
        Assert.That(result.RemovedReceiverFields, Is.Empty);
    }

    [Test]
    public async Task FieldStillUsed_Kept()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Source("""
                private readonly Target _target;

                public Old(Target target)
                {
                    _target = target;
                }

                public void M() => _target.M();

                public string Show() => _target.ToString()!;
            """)));

        var result = await CleanAsync(workspace);

        Assert.That(await TextAsync(result), Does.Contain("_target = target;"));
        Assert.That(result.RemovedReceiverFields, Is.Empty);
    }

    [Test]
    public async Task NonPrivateField_AssignedInConstructor_Kept()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Source("""
                internal readonly Target _target;

                public Old(Target target)
                {
                    _target = target;
                }

                public void M() => _target.M();
            """)));

        var result = await CleanAsync(workspace);

        Assert.That(result.RemovedReceiverFields, Is.Empty);
    }

    [Test]
    public async Task SeveralConstructors_EveryAssignmentRemoved()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Source("""
                private readonly Target _target;

                public Old(Target target)
                {
                    _target = target;
                }

                public Old()
                {
                    _target = new Target();
                }

                public void M() => _target.M();
            """)));

        var result = await CleanAsync(workspace);

        Assert.That(await TextAsync(result), Does.Not.Contain("_target"));
        Assert.That(result.RemovedReceiverFields[0].UnusedConstructorParameters, Is.EqualTo(new[] { "Old(Target): target" }));
    }

    [Test]
    public async Task SeveralConstructors_OneOtherValue_Kept()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Source("""
                private readonly Target _target;

                public Old(Target target)
                {
                    _target = target;
                }

                public Old()
                {
                    _target = Target.Make();
                }

                public void M() => _target.M();
            """)));

        var result = await CleanAsync(workspace);

        Assert.That(await TextAsync(result), Does.Contain("_target = target;").And.Contain("_target = Target.Make();"));
        Assert.That(result.RemovedReceiverFields, Is.Empty);
    }

    [Test]
    public async Task ExpressionBodiedConstructor_GetsEmptyBlock()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Source("""
                private readonly Target _target;

                public Old(Target target) => _target = target;

                public void M() => _target.M();
            """)));

        var result = await CleanAsync(workspace);

        Assert.That(await TextAsync(result), Does.Contain("public Old(Target target) { }").And.Not.Contain("_target"));
    }

    [Test]
    public async Task FieldInAnotherPartialPart_RemovedWithItsAssignment()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Source("""
                public void M() => _target.M();
            }

            public partial class Old
            {
                private readonly Target _target;

                public Old(Target target)
                {
                    _target = target;
                }
            """, "public partial class")));

        var result = await CleanAsync(workspace);

        Assert.That(await TextAsync(result), Does.Not.Contain("_target"));
        Assert.That(result.RemovedReceiverFields, Has.Count.EqualTo(1));
    }
}
