using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests;

[TestFixture]
public class ValidateAndApplyServiceTests
{
    [TearDown]
    public void ResetIdentity()
    {
        OperationContext.Set(null);
    }

    [Test]
    public void Resolve_FromEnginesProvider_ReturnsSingleton()
    {
        using var fake = new FakeWorkspaceManager(WorkspaceAccess.ReadWrite);
        using var provider = new ServiceCollection()
            .AddRoslynSentinelEnginesBasic()
            .AddWorkspaceRoles(fake)
            .BuildServiceProvider();

        var first = provider.GetRequiredService<ValidateAndApplyService>();
        var second = provider.GetRequiredService<ValidateAndApplyService>();

        Assert.That(first, Is.Not.Null);
        Assert.That(second, Is.SameAs(first));
    }

    [Test]
    public async Task ValidateAndApplyAsync_RejectedChangeWithAgentAndNullLedger_ThrowsValidationFailed()
    {
        const string source = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("A.cs", source));
        var manager = workspace.Manager;
        var file = workspace.PathOf("A.cs");
        using var provider = TestTools.ToolContainer(manager);
        // Built by hand: the container's service gets the manager's edit attribution ledger, and this case has none.
        var service = new ValidateAndApplyService(null);
        var validation = provider.GetRequiredService<ValidationEngine>();
        var changes = new Dictionary<FilePathWrapper, string> { [file] = source.Replace("=> 1", "=> \"bad\"") };

        OperationContext.Set(new OperationContext("agent-a", "implementer", "ReplaceSnippet", "rejected change with null ledger", 0));
        var exception = await Assert.ThrowsAsync<WriteRejectedException>(async () =>
            await service.ValidateAndApplyAsync(validation, manager, NullLogger.Instance, changes, "ValidateAndApplyServiceTest"));

        Assert.That(exception!.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
    }

    [Test]
    public async Task ValidateAndApplyAsync_PreImageReadThrowsToolExceptionWithFact_CopiesFactOntoException()
    {
        const string source = "namespace T;\npublic class A\n{\n}\n";
        using var workspace = InMemoryWorkspace.Create(("A.cs", source));
        var file = workspace.PathOf("A.cs");
        using var provider = TestTools.ToolContainer(workspace.Manager);
        var service = provider.GetRequiredService<ValidateAndApplyService>();
        var validation = provider.GetRequiredService<ValidationEngine>();
        var manager = System.Reflection.DispatchProxy.Create<IWorkspaceManager, ThrowingProxy>();
        var fact = new PreImageFact("pre-image");
        ((ThrowingProxy)(object)manager).ToThrow = new PreconditionNotMetException("pre-image read refused") { Facts = [fact] };
        var changes = new Dictionary<FilePathWrapper, string> { [file] = source + "// edit\n" };

        var exception = await Assert.ThrowsAsync<WriteRejectedException>(async () =>
            await service.ValidateAndApplyAsync(validation, manager, NullLogger.Instance, changes, "ValidateAndApplyServiceTest"));

        Assert.That(exception!.ErrorCode, Is.EqualTo(FailureCode.PreconditionNotMet));
        Assert.That(exception.Facts, Has.Count.EqualTo(1));
        Assert.That(exception.Facts[0], Is.EqualTo(fact));
    }

    [Test]
    public async Task ValidateAndApplyAsync_CompileRejection_ThrowsWriteRejectedWithDiagnostics()
    {
        const string source = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("A.cs", source));
        var manager = workspace.Manager;
        var file = workspace.PathOf("A.cs");
        using var provider = TestTools.ToolContainer(manager);
        var service = provider.GetRequiredService<ValidateAndApplyService>();
        var validation = provider.GetRequiredService<ValidationEngine>();
        var changes = new Dictionary<FilePathWrapper, string> { [file] = source.Replace("=> 1", "=> \"bad\"") };

        OperationContext.Set(new OperationContext("agent-a", "implementer", "ReplaceSnippet", "compile rejection throws", 0));
        var exception = await Assert.ThrowsAsync<WriteRejectedException>(async () =>
            await service.ValidateAndApplyAsync(validation, manager, NullLogger.Instance, changes, "ValidateAndApplyServiceTest"));

        Assert.That(exception!.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
        Assert.That(exception.Failure.Diagnostics, Is.Not.Null);
    }

    [Test]
    public async Task ValidateAndApplyAsync_FakeStaleReadRefusal_ThrowsWriteRejectedWithOtherData()
    {
        const string source = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("A.cs", source));
        var file = workspace.PathOf("A.cs");
        using var provider = TestTools.ToolContainer(workspace.Manager);
        var validation = provider.GetRequiredService<ValidationEngine>();
        using var fake = new FakeWorkspaceManager(WorkspaceAccess.ReadWrite);
        // The fake gets the workspace's solution, whose A.cs does not match the text the agent observes below,
        // so the write path's stale-read guard refuses the apply (not a missing-solution throw).
        fake.SetTestSolution(workspace.Manager.CurrentSolution!);
        // A foreign writer on the same file gives the refusal an attribution finding.
        fake.EditAttribution.EditAttributions.Append(file, new OperationContext("agent-b", "coder", "WriteFile", null, 0), EditAttributionOp.Write, "h1");
        var service = new ValidateAndApplyService(fake.EditAttribution);
        var changes = new Dictionary<FilePathWrapper, string> { [file] = source.Replace("=> 1", "=> 2") };

        // The call starts after the foreign write; an earlier start would be refused as ConcurrentEditRefused instead.
        var startSeq = fake.EditAttribution.EditAttributions.CurrentSeq;
        OperationContext.Set(new OperationContext("agent-a", "implementer", "ReplaceSnippet", "stale read throws", startSeq));
        fake.RecordObserved(file, "text the workspace does not hold");
        var exception = await Assert.ThrowsAsync<WriteRejectedException>(async () =>
            await service.ValidateAndApplyAsync(validation, fake, NullLogger.Instance, changes, "ValidateAndApplyServiceTest"));

        Assert.That(exception!.ErrorCode, Is.EqualTo(FailureCode.StaleRead));
        Assert.That(exception.Failure.FailedFiles.Keys, Has.Member((FilePathWrapper)file));
        Assert.That(exception.OtherData, Is.Not.Null.And.Not.Empty);
    }

    // Not sealed: DispatchProxy rejects a sealed base type, so the proxy class must stay inheritable.
    public class ThrowingProxy : System.Reflection.DispatchProxy
    {
        public Exception? ToThrow { get; set; }

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            throw ToThrow!;
        }
    }
}
internal sealed record PreImageFact(string Text) : RoslynSentinel.Common.EngineHints.IEngineHint;
