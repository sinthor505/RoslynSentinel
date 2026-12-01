using System;
using System.IO;
using RoslynSentinel.Common;
using RoslynSentinel.Common.Paths;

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

            var ex = Assert.Throws<ToolNotFoundException>(() => SolutionPathResolver.ResolveSolutionPath(fileName, null, tempDir));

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
}
