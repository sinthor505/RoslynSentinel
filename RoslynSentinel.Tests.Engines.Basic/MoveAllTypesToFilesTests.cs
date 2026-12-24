#pragma warning disable CS8618
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.TypeFiles;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.ErrorVocabulary;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
[Category("BasicRefactoringEngine")] // sentinel:auto-category
public class MoveAllTypesToFilesTests
{
    private IWorkspaceManager _workspaceManager;
    private BasicRefactoringEngine _refactoringEngine;

    [SetUp]
    public void Setup()
    {
        _workspaceManager = FakeWorkspaceManager.ReadWrite();
        _refactoringEngine = Support.Basic.TestTools.Create<BasicRefactoringEngine>(_workspaceManager);
    }

    [TearDown]
    public void TearDown()
    {
        _workspaceManager.Dispose();
    }

    [Test]
    public async Task MoveAllTypesToFiles_MovesAllSecondaryTypes()
    {
        // Arrange
        var solution = TestSolutionBuilder.CreateSolutionWithProject("DummyApp", new[] {
            ("Bundle.cs", @"
namespace MyApp;
public class Alpha { }
public class Beta { }
public class Gamma { }
")
        });
        _workspaceManager.SetTestSolution(solution);

        // Act
        var proposed = await _refactoringEngine.MoveAllTypesToFilesAsync("Bundle.cs");
        var changes = proposed.Changes;

        Assert.That(proposed.Outcome, Is.EqualTo(EditOutcome.Modified));
        // Expect: original file updated + 2 new files (Beta and Gamma; Alpha is primary because it matches no filename)
        // Actually Alpha is first so it's primary; Beta and Gamma get new files
        Assert.That(changes.Count, Is.EqualTo(3), "Should have source + 2 new files");
        Assert.That(changes.Keys.Any(k => k.Contains("Beta.cs")), "Beta should get its own file");
        Assert.That(changes.Keys.Any(k => k.Contains("Gamma.cs")), "Gamma should get its own file");
    }

    [Test]
    public async Task MoveAllTypesToFiles_SingleTypeFile_IsAlreadyInTargetState()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("DummyApp", new[] {
            ("Alpha.cs", @"
namespace MyApp;
public class Alpha { }
")
        });
        _workspaceManager.SetTestSolution(solution);

        var proposed = await _refactoringEngine.MoveAllTypesToFilesAsync("Alpha.cs");

        Assert.That(proposed.Outcome, Is.EqualTo(EditOutcome.AlreadyInTargetState));
        Assert.That(proposed.Changes, Is.Empty);
    }

    [Test]
    public async Task MoveAllTypesToFilesAsync_MissingFile_ThrowsNotFound()
    {
        var solution = TestSolutionBuilder.CreateSolutionWithProject("DummyApp", new[] {
            ("Bundle.cs", @"
namespace App;
public class Alpha { }
")
        });
        _workspaceManager.SetTestSolution(solution);

        await Assert.ThrowsAsync<NotFoundException>(async () =>
            await _refactoringEngine.MoveAllTypesToFilesAsync("Missing.cs"));
    }

    [Test]
    [Category("BasicRefactoringEngine")] // sentinel:auto-category
    public async Task MoveAllTypesToFiles_EolCreatorUnderCrlf_LfSource_IsUniformCrlfAsync()
    {
        // The split-out files are new documents. Under Crlf they must reach disk as uniform CRLF through the chokepoint.
        using var fixture = new TestSolutionFixture();
        using var workspaceManager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        workspaceManager.EolModeOverride = EolMode.Crlf;
        var projectDir = Path.GetDirectoryName(Directory.EnumerateFiles(fixture.SolutionDirectory, "*.csproj", SearchOption.AllDirectories).First())!;
        var bundle = Path.Combine(projectDir, "Bundle.cs");
        await File.WriteAllTextAsync(bundle, "namespace MyApp;\npublic class Alpha { }\npublic class Beta { }\npublic class Gamma { }\n");
        await workspaceManager.LoadSolutionAsync(fixture.SolutionPath);
        var engine = Support.Basic.TestTools.Create<BasicRefactoringEngine>(workspaceManager);

        var changes = (await engine.MoveAllTypesToFilesAsync(bundle)).Changes;
        var applied = await workspaceManager.ApplyProposedChangesAsync(changes, retryCount: 0, validateChanges: false);

        Assert.That(applied.IsError, Is.False, applied.Summary);
        foreach (var splitFile in new[] { Path.Combine(projectDir, "Beta.cs"), Path.Combine(projectDir, "Gamma.cs") })
        {
            Assert.That(File.Exists(splitFile), Is.True, $"{splitFile} should be written");
            var bytes = await File.ReadAllBytesAsync(splitFile);
            Assert.That(bytes.Where((b, i) => b == (byte)'\n' && (i == 0 || bytes[i - 1] != (byte)'\r')).Count(), Is.Zero, $"{splitFile}: no bare LF byte may survive");
            Assert.That(bytes.Contains((byte)'\r'), Is.True, $"{splitFile}: the file must be CRLF");
        }
    }

    [Test]
    public async Task MoveAllTypesToFiles_SameNameDifferentArity_RefusesWithoutWriting()
    {
        // Arrange
        var solution = TestSolutionBuilder.CreateSolutionWithProject("DummyApp", new[] {
            ("Bundle.cs", @"
namespace MyApp;
public class Alpha { }
public class Foo { }
public class Foo<T> { }
")
        });
        _workspaceManager.SetTestSolution(solution);

        // Act and Assert: both moved types map to Foo.cs, so the whole operation is refused and no changes are returned
        await Assert.ThrowsAsync<TargetIneligibleException>(() => _refactoringEngine.MoveAllTypesToFilesAsync("Bundle.cs"));
    }

    [Test]
    public async Task MoveAllTypesToFiles_MovedTypeMapsOntoSourceFile_RefusesWithoutWriting()
    {
        // Arrange
        var solution = TestSolutionBuilder.CreateSolutionWithProject("DummyApp", new[] {
            ("Foo.cs", @"
namespace MyApp;
public class Foo { }
public class Foo<T> { }
")
        });
        _workspaceManager.SetTestSolution(solution);

        // Act and Assert: Foo<T> maps onto the source file Foo.cs, which keeps Foo, so the operation is refused
        await Assert.ThrowsAsync<TargetIneligibleException>(() => _refactoringEngine.MoveAllTypesToFilesAsync("Foo.cs"));
    }
}
