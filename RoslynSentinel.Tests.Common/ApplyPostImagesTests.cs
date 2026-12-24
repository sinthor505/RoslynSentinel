using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.OperationLedger;
using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests.Common;

// ApplyChangesResult.PostImages at the write chokepoint: the exact text written per file (post EOL pre-pass), with no
// entry for no-op writes, deleted files or rolled-back files. Every test uses the real manager, never FakeWorkspaceManager.
[TestFixture]
public class ApplyPostImagesTests
{
    private const string CrlfSource = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";
    private const string MixedSource = "namespace T;\r\npublic class A\n{\r\n    public int X() => 1;\r\n}\r\n";
    private const string MixedSourceWithAddedLine = "namespace T;\r\npublic class A\n{\r\n    public int X() => 1;\r\n    public int Y() => 2;\r\n}\r\n";

    private static PersistentWorkspaceManager NewManager()
    {
        var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        manager.EolModeOverride = EolMode.Crlf;
        manager.SetTestSolution(new AdhocWorkspace().CurrentSolution);
        return manager;
    }

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ApplyPostImages", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Test]
    public async Task Write_PostImageEqualsDiskTextByteForByte()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllBytes(file, Encoding.UTF8.GetBytes(CrlfSource));
            var proposed = CrlfSource.Replace("=> 1", "=> 2");
            using var manager = NewManager();

            var result = await manager.ApplyProposedChangesAsync(
                new() { [file] = proposed }, retryCount: 0, validateChanges: false);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(result.PostImages, Is.Not.Null);
            Assert.That(result.PostImages!.ContainsKey(file), Is.True);
            Assert.That(Encoding.UTF8.GetBytes(result.PostImages[file]!), Is.EqualTo(await File.ReadAllBytesAsync(file)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task EolPrePassChangesEndings_PostImageIsTheDiskTextNotTheProposedText()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllBytes(file, Encoding.UTF8.GetBytes(CrlfSource));
            var proposedLf = CrlfSource.Replace("=> 1", "=> 2").Replace("\r\n", "\n");
            using var manager = NewManager();

            var result = await manager.ApplyProposedChangesAsync(
                new() { [file] = proposedLf }, retryCount: 0, validateChanges: false);

            Assert.That(result.IsError, Is.False, result.Summary);
            var onDisk = await File.ReadAllTextAsync(file);
            Assert.That(onDisk, Is.Not.EqualTo(proposedLf), "the pre-pass must have restored CRLF on a CRLF pre-image");
            Assert.That(result.PostImages![file], Is.EqualTo(onDisk));
            Assert.That(result.PostImages[file], Is.Not.EqualTo(proposedLf));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task NoOpWrite_HasNoPostImageEntry()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllBytes(file, Encoding.UTF8.GetBytes(CrlfSource));
            using var manager = NewManager();

            var result = await manager.ApplyProposedChangesAsync(
                new() { [file] = CrlfSource }, retryCount: 0, validateChanges: false);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(result.NoOpFiles, Does.Contain(file));
            Assert.That(result.PostImages, Is.Not.Null);
            Assert.That(result.PostImages!.ContainsKey(file), Is.False);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task DeletedFile_HasNoPostImageEntry()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllBytes(file, Encoding.UTF8.GetBytes(CrlfSource));
            using var manager = NewManager();

            var result = await manager.ApplyProposedChangesAsync(
                new Dictionary<FilePathWrapper, string>(), retryCount: 0, validateChanges: false,
                deletePaths: new List<FilePathWrapper> { file });

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(result.SucceededFiles, Does.Contain(file));
            Assert.That(result.PostImages, Is.Not.Null);
            Assert.That(result.PostImages!.ContainsKey(file), Is.False);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task NewFile_IsListedInCreatedFiles_AndExistingFileIsNot()
    {
        var dir = NewTempDir();
        try
        {
            var existing = Path.Combine(dir, "A.cs");
            var created = Path.Combine(dir, "B.cs");
            File.WriteAllBytes(existing, Encoding.UTF8.GetBytes(CrlfSource));
            var proposed = CrlfSource.Replace("=> 1", "=> 2");
            using var manager = NewManager();

            var result = await manager.ApplyProposedChangesAsync(
                new()
                {
                    [existing] = proposed,
                    [created] = CrlfSource
                }, retryCount: 0, validateChanges: false);

            Assert.That(result.IsError, Is.False, result.Summary);
            Assert.That(result.SucceededFiles, Does.Contain(created));
            Assert.That(result.CreatedFiles, Is.Not.Null);
            Assert.That(result.CreatedFiles!, Is.EquivalentTo(new[] { created }));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task CreatedFile_ThroughApplyBlobHelper_BlobItemHasCreatedTrue()
    {
        var dir = NewTempDir();
        try
        {
            var existing = Path.Combine(dir, "A.cs");
            var created = Path.Combine(dir, "B.cs");
            File.WriteAllBytes(existing, Encoding.UTF8.GetBytes(CrlfSource));
            var proposed = CrlfSource.Replace("=> 1", "=> 2");
            using var manager = NewManager();
            var result = await manager.ApplyProposedChangesAsync(
                new()
                {
                    [existing] = proposed,
                    [created] = CrlfSource
                }, retryCount: 0, validateChanges: false);
            Assert.That(result.IsError, Is.False, result.Summary);

            var blob = await OperationBlobWriter.WriteApplyBlobAsync("RenameSymbol", "abcd1234", result, dir);

            Assert.That(blob.Written, Is.True, blob.Diagnostic);
            var operations = Path.Combine(dir, ".roslynsentinel", "operations");
            var blobFiles = Directory.GetFiles(operations, "*_abcd1234.json");
            Assert.That(blobFiles, Has.Length.EqualTo(1));
            using var doc = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(blobFiles[0]));
            var items = doc.RootElement.GetProperty("items").EnumerateArray().ToList();

            var createdItem = items.Single(i => i.GetProperty("FilePath").GetString() == created);
            var existingItem = items.Single(i => i.GetProperty("FilePath").GetString() == existing);
            using (Assert.EnterMultipleScope())
            {
                Assert.That(createdItem.GetProperty("Created").GetBoolean(), Is.True);
                Assert.That(existingItem.GetProperty("Created").GetBoolean(), Is.False);
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task RolledBackBatch_HasNoPostImageEntries()
    {
        var dir = NewTempDir();
        try
        {
            var fileA = Path.Combine(dir, "A.cs");
            File.WriteAllBytes(fileA, Encoding.UTF8.GetBytes(MixedSource));
            var fileB = Path.Combine(dir, "B.cs");
            File.WriteAllBytes(fileB, Encoding.UTF8.GetBytes(CrlfSource));
            File.SetAttributes(fileB, FileAttributes.ReadOnly);
            try
            {
                using var manager = NewManager();
                var changes = new Dictionary<FilePathWrapper, string>
                {
                    [fileA] = MixedSourceWithAddedLine,
                    [fileB] = CrlfSource.Replace("=> 1", "=> 2"),
                };

                // A was rolled back and B was refused, so nothing is left changed: a WriteRejectedException.
                var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await manager.ApplyProposedChangesAsync(
                    changes, retryCount: 0, validateChanges: false, rollbackOnPartialFailure: true));

                Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.WriteFailed));
                Assert.That(ex.Failure.PostImages, Is.Not.Null);
                Assert.That(ex.Failure.PostImages!, Is.Empty);
            }
            finally
            {
                File.SetAttributes(fileB, FileAttributes.Normal);
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task RolledBackBatch_IsNotRetried()
    {
        var dir = NewTempDir();
        try
        {
            var fileA = Path.Combine(dir, "A.cs");
            File.WriteAllBytes(fileA, Encoding.UTF8.GetBytes(MixedSource));
            var fileB = Path.Combine(dir, "B.cs");
            File.WriteAllBytes(fileB, Encoding.UTF8.GetBytes(CrlfSource));
            File.SetAttributes(fileB, FileAttributes.ReadOnly);
            try
            {
                using var manager = NewManager();
                var changes = new Dictionary<FilePathWrapper, string>
                {
                    [fileA] = MixedSourceWithAddedLine,
                    [fileB] = CrlfSource.Replace("=> 1", "=> 2"),
                };

                var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await manager.ApplyProposedChangesAsync(
                    changes, retryCount: 0, validateChanges: false, rollbackOnPartialFailure: true));
                Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.WriteFailed));

                File.SetAttributes(fileB, FileAttributes.Normal);
                var retry = await Assert.ThrowsAsync<WriteRejectedException>(async () => await manager.RetryFailedChangesAsync(retryCount: 0));
                Assert.That(retry.ErrorCode, Is.EqualTo(FailureCode.NotFound));

                Assert.That(File.ReadAllText(fileA), Is.EqualTo(MixedSource), "rolled-back A must not be rewritten by a retry");
                Assert.That(File.ReadAllText(fileB), Is.EqualTo(CrlfSource), "B was never written and must not be written by a retry");
            }
            finally
            {
                File.SetAttributes(fileB, FileAttributes.Normal);
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task RollbackFails_NamesTheFileLeftChanged()
    {
        var dir = NewTempDir();
        var fileA = Path.Combine(dir, "A.cs");
        var fileB = Path.Combine(dir, "B.cs");
        FileStream? lockB = null;
        try
        {
            File.WriteAllBytes(fileA, Encoding.UTF8.GetBytes(MixedSource));
            File.WriteAllBytes(fileB, Encoding.UTF8.GetBytes(CrlfSource));
            // Holding B open with FileShare.Read makes its write fail with a sharing violation, which the write loop retries.
            lockB = new FileStream(fileB, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var manager = NewManager();
            var changes = new Dictionary<FilePathWrapper, string>
            {
                [fileA] = MixedSourceWithAddedLine,
                [fileB] = CrlfSource.Replace("=> 1", "=> 2"),
            };

            var applyTask = manager.ApplyProposedChangesAsync(
                changes, retryCount: 10, validateChanges: false, rollbackOnPartialFailure: true);

            // A is written first, but the write chokepoint normalizes line endings, so A never matches MixedSourceWithAddedLine
            // byte for byte. Wait until A's text on disk has changed from MixedSource. The rollback runs only after B's retries
            // are exhausted, so the read-only flag set here lands before the restore.
            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
            while (ReadSharedText(fileA) is not string written || written == MixedSource)
            {
                if (DateTime.UtcNow > deadline)
                {
                    // Let the apply finish before failing, so the finally block does not race Directory.Delete against it.
                    await applyTask;
                    Assert.Fail("A was not written within 10 seconds");
                }
                await Task.Delay(50);
            }
            File.SetAttributes(fileA, FileAttributes.ReadOnly);

            // The rollback of A could not restore it, so A stays changed: a PartialWriteException.
            var ex = await Assert.ThrowsAsync<PartialWriteException>(async () => await applyTask);

            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.WriteFailed));
            Assert.That(ex.Failure.RollbackFailedFiles, Is.Not.Null);
            Assert.That(ex.Failure.RollbackFailedFiles!, Is.EquivalentTo(new[] { fileA }));
        }
        finally
        {
            lockB?.Dispose();
            File.SetAttributes(fileA, FileAttributes.Normal);
            File.SetAttributes(fileB, FileAttributes.Normal);
            Directory.Delete(dir, recursive: true);
        }
    }

    private static string? ReadSharedText(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        catch (IOException)
        {
            return null;
        }
    }

    [Test]
    public async Task PartialFailureWithoutRollback_HasPostImageOnlyForTheWrittenFile()
    {
        var dir = NewTempDir();
        try
        {
            var fileA = Path.Combine(dir, "A.cs");
            File.WriteAllBytes(fileA, Encoding.UTF8.GetBytes(MixedSource));
            var fileB = Path.Combine(dir, "B.cs");
            File.WriteAllBytes(fileB, Encoding.UTF8.GetBytes(CrlfSource));
            File.SetAttributes(fileB, FileAttributes.ReadOnly);
            try
            {
                using var manager = NewManager();
                var changes = new Dictionary<FilePathWrapper, string>
                {
                    [fileA] = MixedSourceWithAddedLine,
                    [fileB] = CrlfSource.Replace("=> 1", "=> 2"),
                };

                // A was written and kept, so the write is partial: a PartialWriteException carrying the images (D12).
                var ex = await Assert.ThrowsAsync<PartialWriteException>(async () => await manager.ApplyProposedChangesAsync(
                    changes, retryCount: 0, validateChanges: false, rollbackOnPartialFailure: false));

                Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.WriteFailed));
                Assert.That(ex.Failure.PostImages!.ContainsKey(fileA), Is.True);
                Assert.That(ex.Failure.PostImages.ContainsKey(fileB), Is.False);
                Assert.That(ex.Failure.PostImages[fileA], Is.EqualTo(await File.ReadAllTextAsync(fileA)));
            }
            finally
            {
                File.SetAttributes(fileB, FileAttributes.Normal);
            }
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
