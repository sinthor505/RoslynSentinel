using System;
using System.IO;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests;

[TestFixture]
[Category("SolutionPathResolver")]
public class SolutionPathResolverTests
{
    [Test]
    public void Resolve_RelativePath_FallsBackToBaseRepoDirectory()
    {
        string tempDir = Path.Combine(ScratchRoot.Resolve(), "SolutionPathResolverTests", Guid.NewGuid().ToString("N"));
        string fileName = $"rs-resolver-{Guid.NewGuid():N}.slnx";
        try
        {
            Directory.CreateDirectory(tempDir);
            File.WriteAllText(Path.Combine(tempDir, fileName), string.Empty);

            string resolved = SolutionPathResolver.ResolveSolutionPath(fileName, null, tempDir);

            Assert.That(resolved, Is.EqualTo(Path.GetFullPath(Path.Combine(tempDir, fileName))));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public void Resolve_MissingFile_ThrowsToolNotFound()
    {
        string tempDir = Path.Combine(ScratchRoot.Resolve(), "SolutionPathResolverTests", Guid.NewGuid().ToString("N"));
        string fileName = $"does-not-exist-{Guid.NewGuid():N}.slnx";
        try
        {
            Directory.CreateDirectory(tempDir);

            var ex = Assert.Throws<NotFoundException>(() => SolutionPathResolver.ResolveSolutionPath(fileName, null, tempDir));

            Assert.That(ex, Is.Not.Null);
            Assert.That(ex!.MissingTargetKind, Is.EqualTo(MissingTargetKinds.File));
            Assert.That(ex.MissingTargetName, Is.EqualTo(fileName));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Test]
    public void Resolve_MissingFile_CarriesSearchHintForTheBaseDirectory()
    {
        var baseDirectory = Path.Combine(ScratchRoot.Resolve(), "SolutionPathResolverTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(baseDirectory);
        try
        {
            var ex = Assert.Throws<NotFoundException>(
                () => SolutionPathResolver.ResolveSolutionPath("DoesNotExist.slnx", null, baseDirectory));

            Assert.That(ex!.Facts, Is.EqualTo(new[] { new SolutionSearchHint(Path.GetFullPath(baseDirectory)) }));
        }
        finally
        {
            Directory.Delete(baseDirectory, recursive: true);
        }
    }

    [Test]
    public void Resolve_RelativePathWrappedInQuotes_CandidatesHaveNoQuotes()
    {
        // Reproduces the reported bug: solutionPath arrives as "'./Samples/Foo/Foo.sln'"
        // (single quotes baked into the string itself, not a shell artifact).
        const string quotedPath = "'./Samples/DoesNotExist/DoesNotExist.sln'";

        var ex = Assert.Throws<NotFoundException>(
            () => SolutionPathResolver.ResolveSolutionPath(quotedPath, null, null));

        var triedCandidates = ex!.Message.Split("Tried: ")[1];
        Assert.That(triedCandidates, Does.Not.Contain("'"),
            "Resolved candidate paths must not contain a literal wrapping single quote.");
        Assert.That(triedCandidates, Does.Not.Contain("\""),
            "Resolved candidate paths must not contain a literal wrapping double quote.");
        Assert.That(ex.Message, Does.Contain("DoesNotExist.sln"),
            "The underlying filename must still appear in the error for diagnosability.");
    }

    [Test]
    public void Resolve_PathWithSurroundingWhitespace_IsTrimmedBeforeResolutionAsync()
    {
        const string paddedPath = "  ./Samples/DoesNotExist/DoesNotExist.sln  \n";

        var ex = Assert.Throws<NotFoundException>(
            () => SolutionPathResolver.ResolveSolutionPath(paddedPath, null, null));

        var triedCandidates = ex!.Message.Split("Tried: ")[1];
        Assert.That(triedCandidates, Does.Not.Contain("  ./").And.Not.Contain(" ./"),
            "Leading whitespace must be trimmed before the path is combined with base directories.");
    }

    [Test]
    public void Resolve_BaseRepoDirWrappedInQuotes_IsSanitizedBeforeCombineAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "RoslynSentinelTests_" + Guid.NewGuid());
        Directory.CreateDirectory(tempDir);
        try
        {
            var quotedBaseRepoDir = $"\"{tempDir}\"";

            var ex = Assert.Throws<NotFoundException>(
                () => SolutionPathResolver.ResolveSolutionPath("Missing.sln", quotedBaseRepoDir, null));

            Assert.That(ex!.Message, Does.Contain(Path.Combine(tempDir, "Missing.sln")),
                "A quoted baseRepoDir must still be usable to build the combined candidate path.");
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    [Description("Regression (ContosoOrders live agent run, attempt 6): an agent fabricated a "
                 + "plausible-looking but nonexistent baseRepoDir (a macOS-style "
                 + "/Users/.../workspaces/... path on a Windows host) instead of omitting the "
                 + "argument as the tool description recommends for relative paths. The prior "
                 + "behavior silently dropped that candidate and fell through to the server-wide "
                 + "BaseRepoDirectory default, which happened to also resolve the same relative "
                 + "solutionPath - but to an unintended sibling directory, with no error raised to "
                 + "signal the mismatch. A nonexistent baseRepoDir must fail fast and say so, not "
                 + "be silently discarded.")]
    public void Resolve_BaseRepoDirDoesNotExist_ThrowsInvalidArgumentInsteadOfSilentlyFallingThroughAsync()
    {
        var nonexistentBaseRepoDir = Path.Combine(Path.GetTempPath(), "RoslynSentinelTests_DoesNotExist_" + Guid.NewGuid());

        var baseDirectory = Path.GetFullPath(Path.GetTempPath());

        var ex = Assert.Throws<InvalidArgumentException>(
            () => SolutionPathResolver.ResolveSolutionPath("Samples/Foo/Foo.sln", nonexistentBaseRepoDir, baseDirectory));

        Assert.That(ex!.ErrorCode, Is.EqualTo(FailureCode.InvalidArgument));
        Assert.That(ex.Message, Does.Contain(nonexistentBaseRepoDir),
            "ErrorData must name the specific nonexistent baseRepoDir that was rejected.");
        Assert.That(ex.Facts, Is.EqualTo(new[] { new SolutionSearchHint(baseDirectory) }));
    }
}
