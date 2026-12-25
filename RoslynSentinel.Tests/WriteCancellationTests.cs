using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests;

// A cancel is honoured until the first file is touched; from then on the write, rollback and undo record ignore the token.
// The cancel point is deterministic: the InMemoryFileSystem hooks BeforeRead (pre-image read) and BeforeChange (write, delete).
[TestFixture]
public class WriteCancellationTests
{
    private const string SourceA = "namespace T;\r\npublic class A\r\n{\r\n}\r\n";
    private const string SourceB = "namespace T;\r\npublic class B\r\n{\r\n}\r\n";

    private InMemoryWorkspace _workspace = null!;
    private FakeWorkspaceManager _fake = null!;
    private CancellationTokenSource _cancel = null!;
    private FilePathWrapper _a;
    private FilePathWrapper _b;

    [SetUp]
    public void Setup()
    {
        _workspace = InMemoryWorkspace.Create(("A.cs", SourceA), ("B.cs", SourceB));
        _fake = FakeWorkspaceManager.ReadWrite();
        _fake.SetTestSolution(_workspace.Manager.CurrentSolution!);
        _cancel = new CancellationTokenSource();
        _a = _workspace.PathOf("A.cs");
        _b = _workspace.PathOf("B.cs");
    }

    [TearDown]
    public void TearDown()
    {
        _cancel.Dispose();
        _fake.Dispose();
        _workspace.Dispose();
    }

    private Dictionary<FilePathWrapper, string> EditBoth() => new()
    {
        [_a] = SourceA + "// edited\r\n",
        [_b] = SourceB + "// edited\r\n",
    };

    private string? Stored(FilePathWrapper path) => _fake.ReadStoredText(path);

    [Test]
    public async Task CancelBeforeFirstWrite_ThrowsCancelled_AndWritesNothing()
    {
        var changes = 0;
        _fake.Files.BeforeRead = _ => _cancel.Cancel();
        _fake.Files.BeforeChange = _ => changes++;

        var thrown = await Assert.CatchAsync<OperationCanceledException>(async () =>
            await _fake.ApplyProposedChangesAsync(EditBoth(), validateChanges: false, cancellationToken: _cancel.Token));

        Assert.That(ToolErrorDetail.ToResultError(thrown!, "apply").ErrorCode, Is.EqualTo(FailureCode.Cancelled));
        Assert.That(changes, Is.Zero);
        Assert.That(Stored(_a), Is.EqualTo(SourceA));
        Assert.That(Stored(_b), Is.EqualTo(SourceB));
    }

    [Test]
    public async Task CancelDuringWriteLoop_WritesEveryFile_AndLeavesAnUndoRecord()
    {
        var root = Path.Combine(ScratchRoot.Resolve(), "write-cancellation-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            // The undo blob goes under the solution file's directory; the in-memory solution has no file path of its own.
            _fake.SolutionPath = Path.Combine(root, "Fake.slnx");
            using var provider = TestTools.ToolContainer(_workspace.Manager);
            _fake.Files.BeforeChange = _ => _cancel.Cancel();

            var outcome = await new ValidateAndApplyService(null).ValidateAndApplyAsync(
                provider.GetRequiredService<ValidationEngine>(), _fake, NullLogger.Instance, EditBoth(), "WriteCancellationTest",
                cancellationToken: _cancel.Token);

            Assert.That(_cancel.IsCancellationRequested, Is.True);
            Assert.That(Stored(_a), Does.Contain("// edited"));
            Assert.That(Stored(_b), Does.Contain("// edited"));
            Assert.That(outcome.ChangeId, Is.Not.Null);
            var blob = Directory.GetFiles(Path.Combine(root, ".roslynsentinel", "operations"), $"*{outcome.ChangeId}.json").Single();
            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(blob));
            Assert.That(json.RootElement.GetProperty("items").GetArrayLength(), Is.EqualTo(2));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Test]
    public async Task CancelDuringDeleteLoop_DeletesEveryFile()
    {
        _fake.Files.BeforeChange = _ => _cancel.Cancel();

        var result = await _fake.ApplyProposedChangesAsync([], validateChanges: false, cancellationToken: _cancel.Token, deletePaths: [_a, _b]);

        Assert.That(result.SucceededFiles, Has.Count.EqualTo(2));
        Assert.That(Stored(_a), Is.Null);
        Assert.That(Stored(_b), Is.Null);
    }

    [Test]
    public async Task CancelDuringPartialFailure_StillRollsBack()
    {
        var changes = 0;
        _fake.Files.BeforeChange = _ =>
        {
            changes++;
            if (changes == 1)
            {
                _cancel.Cancel();
            }
            else if (changes == 2)
            {
                throw new IOException("injected write failure");
            }
        };

        var thrown = await Assert.CatchAsync<SentinelException>(async () =>
            await _fake.ApplyProposedChangesAsync(EditBoth(), retryCount: 0, validateChanges: false, rollbackOnPartialFailure: true, cancellationToken: _cancel.Token));

        Assert.That(((IWriteFailure)thrown!).Failure.RolledBackFiles, Has.Count.EqualTo(1));
        Assert.That(Stored(_a), Is.EqualTo(SourceA));
        Assert.That(Stored(_b), Is.EqualTo(SourceB));
    }

    [Test]
    public async Task CancelledRetry_WritesNothing_AndKeepsTheCachedContent()
    {
        var edit = new Dictionary<FilePathWrapper, string> { [_a] = SourceA + "// edited\r\n" };
        _fake.Files.BeforeChange = _ => throw new IOException("injected write failure");
        await Assert.CatchAsync<SentinelException>(async () =>
            await _fake.ApplyProposedChangesAsync(edit, retryCount: 0, validateChanges: false));
        _fake.Files.BeforeChange = null;

        _fake.Files.BeforeRead = _ => _cancel.Cancel();
        await Assert.CatchAsync<OperationCanceledException>(async () =>
            await _fake.RetryFailedChangesAsync(retryCount: 0, cancellationToken: _cancel.Token));
        Assert.That(Stored(_a), Is.EqualTo(SourceA));

        _fake.Files.BeforeRead = null;
        var retried = await _fake.RetryFailedChangesAsync(retryCount: 0);

        Assert.That(retried.SucceededFiles, Has.Count.EqualTo(1));
        Assert.That(Stored(_a), Does.Contain("// edited"));
    }

    [Test]
    public async Task RetryOverAHalfWrittenFile_Writes_AndRemembersTheTextBeforeTheFailedCall()
    {
        var intended = SourceA + "// edited\r\n";
        _fake.Files.BeforeChange = path =>
        {
            _fake.Files.BeforeChange = null;
            _fake.Files.WriteAllTextAsync(_a, intended[..10], null, CancellationToken.None).GetAwaiter().GetResult();
            throw new IOException("injected write failure");
        };
        await Assert.CatchAsync<SentinelException>(async () =>
            await _fake.ApplyProposedChangesAsync(new Dictionary<FilePathWrapper, string> { [_a] = intended }, retryCount: 0, validateChanges: false));

        ApplyChangesResult retried;
        try
        {
            retried = await _fake.RetryFailedChangesAsync(retryCount: 0);
        }
        catch (WriteRejectedException ex) when (ex.Failure.RefusalCode == FailureCode.FoldPending)
        {
            // The workspace first folds the half-written text in; the cached content survives that refusal.
            retried = await _fake.RetryFailedChangesAsync(retryCount: 0);
        }

        Assert.That(Stored(_a), Is.EqualTo(intended));
        Assert.That(retried.PreImages![(string)_a], Is.EqualTo(SourceA));
    }

    [Test]
    public async Task WriteRetries_AreBounded_WhateverTheCallerAsks()
    {
        var attempts = 0;
        _fake.Files.BeforeChange = _ =>
        {
            attempts++;
            throw new IOException("injected write failure");
        };
        var edit = new Dictionary<FilePathWrapper, string> { [_a] = SourceA + "// edited\r\n" };

        await Assert.CatchAsync<SentinelException>(async () =>
            await _fake.ApplyProposedChangesAsync(edit, retryCount: 1000, validateChanges: false));

        // One attempt plus at most ten retries.
        Assert.That(attempts, Is.EqualTo(11));
    }
}
