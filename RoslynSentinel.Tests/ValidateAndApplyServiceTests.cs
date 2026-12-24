using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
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
    public async Task ValidateAndApplyAsync_RejectedChangeWithAgentAndNullLedger_ReturnsValidationFailed()
    {
        const string source = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";
        using var workspace = InMemoryWorkspace.Create(("A.cs", source));
        var manager = workspace.Manager;
        var file = workspace.PathOf("A.cs");
        // FakeWorkspaceManager does not implement IEditAttributionLedgerProvider, so this service has a null ledger.
        using var provider = TestTools.ToolContainer(manager);
        var service = provider.GetRequiredService<ValidateAndApplyService>();
        var validation = provider.GetRequiredService<ValidationEngine>();
        var changes = new Dictionary<FilePathWrapper, string> { [file] = source.Replace("=> 1", "=> \"bad\"") };

        OperationContext.Set(new OperationContext("agent-a", "implementer", "ReplaceSnippet", "rejected change with null ledger", 0));
        var result = await service.ValidateAndApplyAsync(
            validation, manager, NullLogger.Instance, changes, "ValidateAndApplyServiceTest");

        Assert.That(result.Error, Is.Not.Null);
        Assert.That(result.Error!.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
    }

    [Test]
    public async Task ValidateAndApplyAsync_PreImageReadThrowsToolExceptionWithFact_CopiesFactOntoError()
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

        var result = await service.ValidateAndApplyAsync(
            validation, manager, NullLogger.Instance, changes, "ValidateAndApplyServiceTest");

        Assert.That(result.Error, Is.Not.Null);
        Assert.That(result.Error!.ErrorCode, Is.EqualTo(FailureCode.PreconditionNotMet));
        Assert.That(result.Error.Facts, Has.Count.EqualTo(1));
        Assert.That(result.Error.Facts[0], Is.EqualTo(fact));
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
