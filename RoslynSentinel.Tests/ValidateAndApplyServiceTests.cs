using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Battery.Basic;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests;

[TestFixture]
public class ValidateAndApplyServiceTests
{
    [TearDown]
    public void ResetIdentity()
    {
        ToolCallContext.Set(null);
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
        var service = TestEngines.ValidateAndApplyService(manager);
        var validation = TestEngines.ValidationEngine(manager, TestEngines.DiffEngine(), NullLogger<ValidationEngine>.Instance);
        var changes = new Dictionary<FilePathWrapper, string> { [file] = source.Replace("=> 1", "=> \"bad\"") };

        ToolCallContext.Set(new ToolCallContext("agent-a", "implementer", "ReplaceSnippet", "rejected change with null ledger", 0));
        var result = await service.ValidateAndApplyAsync(
            validation, manager, NullLogger.Instance, changes, "ValidateAndApplyServiceTest");

        Assert.That(result.Error, Is.Not.Null);
        Assert.That(result.Error!.ErrorCode, Is.EqualTo(ToolErrorCode.ValidationFailed));
    }
}
