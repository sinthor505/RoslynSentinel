using NUnit.Framework;

using RoslynSentinel.Common.ContentHash;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests;

// A file a rollback cannot restore stays changed on disk, so the workspace and the observed state have to show that content.
// The failures are injected through the InMemoryFileSystem hooks BeforeRead (pre-image read) and BeforeChange (write, delete).
[TestFixture]
public class PartialWriteRollbackTests
{
    private const string SourceA = "namespace T;\r\npublic class A\r\n{\r\n}\r\n";
    private const string SourceB = "namespace T;\r\npublic class B\r\n{\r\n}\r\n";

    private InMemoryWorkspace _workspace = null!;
    private FakeWorkspaceManager _fake = null!;
    private FilePathWrapper _a;
    private FilePathWrapper _b;

    [SetUp]
    public void Setup()
    {
        _workspace = InMemoryWorkspace.Create(("A.cs", SourceA), ("B.cs", SourceB));
        _fake = FakeWorkspaceManager.ReadWrite();
        _fake.SetTestSolution(_workspace.Manager.CurrentSolution!);
        _a = _workspace.PathOf("A.cs");
        _b = _workspace.PathOf("B.cs");
    }

    [TearDown]
    public void TearDown()
    {
        _fake.Dispose();
        _workspace.Dispose();
    }

    private Dictionary<FilePathWrapper, string> EditBoth() => new()
    {
        [_a] = SourceA + "// edited\r\n",
        [_b] = SourceB + "// edited\r\n",
    };

    private Task<string?> Memory(FilePathWrapper path) => _fake.GetDocumentTextAsync(path, ReadSource.Committed, CancellationToken.None);

    private async Task<PartialWriteException> ApplyExpectingPartialWriteAsync()
    {
        var thrown = await Assert.ThrowsAsync<PartialWriteException>(async () =>
            await _fake.ApplyProposedChangesAsync(EditBoth(), retryCount: 0, validateChanges: false, rollbackOnPartialFailure: true));
        return thrown!;
    }

    private async Task AssertLeftChangedAndInSyncAsync(PartialWriteException thrown)
    {
        var stored = _fake.ReadStoredText(_a);
        var memory = await Memory(_a);
        var observed = _fake.TryGetObservedHash(_a, out var hash);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(stored, Does.Contain("// edited"));
            Assert.That(memory, Is.EqualTo(stored));
            Assert.That(observed, Is.True);
            Assert.That(hash, Is.EqualTo(ContentFingerprint.Compute(stored!)));
            Assert.That(thrown.Failure.RollbackFailedFiles, Is.EqualTo(new[] { (string)_a }));
            Assert.That(thrown.Failure.SucceededFiles, Is.EqualTo(new[] { (string)_a }));
            Assert.That(thrown.Failure.PostImages![_a], Is.EqualTo(stored));
            Assert.That(thrown.Files.Where(f => f.FilePath == (string)_a).Select(f => f.State), Is.EqualTo(new[] { WriteFailureFileState.NotRestored }));
            Assert.That(_fake.ReadStoredText(_b), Is.EqualTo(SourceB));
            Assert.That(await Memory(_b), Is.EqualTo(SourceB));
        }
    }

    [Test]
    public async Task FailedRestore_MemoryEqualsDisk()
    {
        // Change 1 writes A, change 2 is the failing write of B, change 3 is the failing restore of A.
        var changes = 0;
        _fake.Files.BeforeChange = _ =>
        {
            if (++changes > 1)
            {
                throw new IOException("injected failure");
            }
        };

        var thrown = await ApplyExpectingPartialWriteAsync();

        Assert.That(changes, Is.EqualTo(3));
        await AssertLeftChangedAndInSyncAsync(thrown);
    }

    [Test]
    public async Task UnreadablePreImage_RollbackKeepsTheFile()
    {
        _fake.Files.BeforeRead = path =>
        {
            if (string.Equals(path, _a, StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("injected read failure");
            }
        };
        _fake.Files.BeforeChange = path =>
        {
            if (string.Equals(path, _b, StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("injected write failure");
            }
        };

        var thrown = await ApplyExpectingPartialWriteAsync();

        await AssertLeftChangedAndInSyncAsync(thrown);
    }
}
