using System.Text;

using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Common;

// Concurrent-edit refusal at the write chokepoint: a batch is refused when a different agent wrote one of its targets
// after the calling tool started. Every test uses the real manager, never FakeWorkspaceManager.
[TestFixture]
public class EditAttributionConflictRefusalTests
{
    private const string CrlfSource = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";

    [SetUp]
    public void SetUpIdentity()
    {
        ResetIdentity();
    }

    [TearDown]
    public void ResetIdentity()
    {
        OperationContext.Set(null);
    }

    private static PersistentWorkspaceManager NewManager()
    {
        var manager = Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);
        manager.EolModeOverride = EolMode.Crlf;
        manager.SetTestSolution(new AdhocWorkspace().CurrentSolution);
        return manager;
    }

    private static string NewTempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "EditAttributionConflictRefusal", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static string Variant(int n) => CrlfSource.Replace("=> 1", $"=> {n}");

    private static void Seed(string file) => File.WriteAllBytes(file, Encoding.UTF8.GetBytes(CrlfSource));

    [Test]
    public async Task DifferentAgentWroteAfterStart_RefusesNamesWriterAndWritesNothing()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            Seed(file);
            var bContent = Variant(3);
            using var manager = NewManager();

            OperationContext.Set(new OperationContext("B", "implementer", "Member", "add Foo", 0));
            await manager.ApplyProposedChangesAsync(
                new() { [file] = bContent }, retryCount: 0, validateChanges: false);

            OperationContext.Set(new OperationContext("A", "coder", "ReplaceSnippet", "rename the constant", 0));
            var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false));

            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.ConcurrentEditRefused));
            Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.ConcurrentEditRefused));
            Assert.That(ex.Failure.Facts.OfType<RoslynSentinel.Engines.Core.NotFound.ReadTargetHint>(), Is.EqualTo(new[] { new RoslynSentinel.Engines.Core.NotFound.ReadTargetHint(file) }));
            var writer = ex.Failure.Facts.OfType<RoslynSentinel.Common.EngineHints.OtherAgentHint>().Single();
            Assert.That(writer.Key, Is.EqualTo(RoslynSentinel.Common.EngineHints.OtherAgentHintKey.FileWriter));
            Assert.That(writer.AgentId, Is.EqualTo("B"));
            Assert.That(writer.AgentType, Is.EqualTo("implementer"));
            Assert.That(writer.Tool, Is.EqualTo("Member"));
            Assert.That(writer.Reason, Is.EqualTo("add Foo"));
            Assert.That(writer.UtcTime, Is.Not.Null);
            Assert.That(writer.Path, Is.EqualTo(file));
            Assert.That(ex.Failure.FailedFiles.ContainsKey(file), Is.True);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(bContent));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task SameAgent_IsNotRefused()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            Seed(file);
            using var manager = NewManager();
            OperationContext.Set(new OperationContext("A", "coder", "ReplaceSnippet", "first write", 0));

            await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false);

                        await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(3) }, retryCount: 0, validateChanges: false);
            Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(Variant(3)));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task SuccessfulWrite_RecordsTheWriteTimeOnTheCall()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            Seed(file);
            using var manager = NewManager();
            var context = new OperationContext("A", "coder", "ReplaceSnippet", "stamp test", 0);
            OperationContext.Set(context);
            var before = DateTime.UtcNow;

            await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false);

            Assert.That(context.LastWriteUtc, Is.Not.Null);
            Assert.That(context.LastWriteUtc!.Value, Is.GreaterThanOrEqualTo(before).And.LessThanOrEqualTo(DateTime.UtcNow));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task RefusedWrite_DoesNotRecordAWriteTime()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            Seed(file);
            using var manager = NewManager();

            OperationContext.Set(new OperationContext("B", "implementer", "Member", "add Foo", 0));
            await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(3) }, retryCount: 0, validateChanges: false);

            var context = new OperationContext("A", "coder", "ReplaceSnippet", "stamp test", 0);
            OperationContext.Set(context);
            var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false));

            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.ConcurrentEditRefused));
            Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.ConcurrentEditRefused));
            Assert.That(context.LastWriteUtc, Is.Null);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task NullAgentIds_CallerWithoutIdentity_IsNotRefused()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            Seed(file);
            using var manager = NewManager();

            OperationContext.Set(new OperationContext("B", "implementer", "Member", "add Foo", 0));
            var writeB = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(3) }, retryCount: 0, validateChanges: false);
            Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(writeB), Is.False, writeB.Summary);

            OperationContext.Set(new OperationContext(null, null, "ReplaceSnippet", "anonymous call", 0));
            var anonymous = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(4) }, retryCount: 0, validateChanges: false);
            Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(anonymous), Is.False, anonymous.Summary);

            OperationContext.Set(null);
            var noContext = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(5) }, retryCount: 0, validateChanges: false);
            Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(noContext), Is.False, noContext.Summary);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task NullAgentIds_AnonymousWriter_IsNotRefused()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            Seed(file);
            using var manager = NewManager();

            OperationContext.Set(null);
            var anonymousWrite = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(3) }, retryCount: 0, validateChanges: false);
            Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(anonymousWrite), Is.False, anonymousWrite.Summary);

            OperationContext.Set(new OperationContext("A", "coder", "ReplaceSnippet", "rename the constant", 0));
            var result = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(4) }, retryCount: 0, validateChanges: false);
            Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(result), Is.False, result.Summary);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task WriterBeforeCallStart_IsNotRefused()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            Seed(file);
            using var manager = NewManager();

            OperationContext.Set(new OperationContext("B", "implementer", "Member", "add Foo", 0));
            var writeB = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(3) }, retryCount: 0, validateChanges: false);
            Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(writeB), Is.False, writeB.Summary);

            var startSeq = manager.EditAttribution.EditAttributions.CurrentSeq;
            OperationContext.Set(new OperationContext("A", "coder", "ReplaceSnippet", "after B", startSeq));
            var result = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(2) }, retryCount: 0, validateChanges: false);
            Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(result), Is.False, result.Summary);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task ExactRestore_IsNotRefused()
    {
        var dir = NewTempDir();
        try
        {
            var file = Path.Combine(dir, "A.cs");
            Seed(file);
            using var manager = NewManager();

            OperationContext.Set(new OperationContext("B", "implementer", "Member", "add Foo", 0));
            var writeB = await manager.ApplyProposedChangesAsync(
                new() { [file] = Variant(3) }, retryCount: 0, validateChanges: false);
            Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(writeB), Is.False, writeB.Summary);

            OperationContext.Set(new OperationContext("A", "coder", "ReplaceSnippet", "undo", 0));
            var restore = await manager.ApplyProposedChangesAsync(
                new() { [file] = CrlfSource }, retryCount: 0, validateChanges: false, exactRestore: true);
            Assert.That(RoslynSentinel.Tests.Support.Basic.ServiceError.IsError(restore), Is.False, restore.Summary);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public async Task RefusedBatch_WritesNothing_AndNamesEveryConflict()
    {
        var dir = NewTempDir();
        try
        {
            var file1 = Path.Combine(dir, "F1.cs");
            var file2 = Path.Combine(dir, "F2.cs");
            var file3 = Path.Combine(dir, "F3.cs");
            Seed(file1);
            Seed(file2);
            using var manager = NewManager();

            OperationContext.Set(new OperationContext("B", "implementer", "Member", "add Foo", 0));
            await manager.ApplyProposedChangesAsync(
                new() { [file1] = Variant(3), [file2] = Variant(3) }, retryCount: 0, validateChanges: false);
            var file1Before = await File.ReadAllTextAsync(file1);
            var file2Before = await File.ReadAllTextAsync(file2);

            OperationContext.Set(new OperationContext("A", "coder", "ReplaceSnippet", "batch", 0));
            var ex = await Assert.ThrowsAsync<WriteRejectedException>(async () => await manager.ApplyProposedChangesAsync(
                new() { [file1] = Variant(2), [file2] = Variant(2), [file3] = CrlfSource },
                retryCount: 0, validateChanges: false));

            Assert.That(ex.ErrorCode, Is.EqualTo(FailureCode.ConcurrentEditRefused));
            Assert.That(ex.Failure.RefusalCode, Is.EqualTo(FailureCode.ConcurrentEditRefused));
            Assert.That(ex.Failure.FailedFiles.Count, Is.EqualTo(2));
            Assert.That(ex.Failure.FailedFiles.ContainsKey(file1), Is.True);
            Assert.That(ex.Failure.FailedFiles.ContainsKey(file2), Is.True);
            Assert.That(ex.Failure.FailedFiles.ContainsKey(file3), Is.False);
            Assert.That(File.Exists(file3), Is.False);
            Assert.That(await File.ReadAllTextAsync(file1), Is.EqualTo(file1Before));
            Assert.That(await File.ReadAllTextAsync(file2), Is.EqualTo(file2Before));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
