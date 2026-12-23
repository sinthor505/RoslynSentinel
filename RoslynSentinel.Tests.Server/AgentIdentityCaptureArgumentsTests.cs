using System.Text.Json;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;

namespace RoslynSentinel.Tests.Server;

// Enter latches the static AgentOperatingModeOptions, so this must not run beside other tests that touch it.
[TestFixture]
[NonParallelizable]
public class AgentIdentityCaptureArgumentsTests
{
    [SetUp]
    public void SetUp()
    {
        AgentOperatingModeOptions.Configure(System.Array.Empty<string>());
        OperationContext.Set(null);
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        AgentOperatingModeOptions.Configure(System.Array.Empty<string>());
    }

    [Test]
    public void Enter_SnapshotsArgumentsWithoutIdentityKeys()
    {
        var arguments = new Dictionary<string, JsonElement>
        {
            [AgentIdentityCapture.AgentIdKey] = JsonSerializer.SerializeToElement("agent-1"),
            [AgentIdentityCapture.AgentTypeKey] = JsonSerializer.SerializeToElement("implementer"),
            [AgentIdentityCapture.SessionIdKey] = JsonSerializer.SerializeToElement("session-1"),
            ["symbolName"] = JsonSerializer.SerializeToElement("Run"),
            ["maxResults"] = JsonSerializer.SerializeToElement(5),
        };

        AgentIdentityCapture.Enter("Search", arguments, () => 0);
        arguments["symbolName"] = JsonSerializer.SerializeToElement("Changed");
        arguments["added"] = JsonSerializer.SerializeToElement(true);

        var snapshot = ToolCallContext.Current!.Arguments!;
        Assert.That(snapshot.Keys, Is.EquivalentTo(new[] { "symbolName", "maxResults" }));
        Assert.That(snapshot["symbolName"].GetString(), Is.EqualTo("Run"));
        Assert.That(snapshot["maxResults"].GetInt32(), Is.EqualTo(5));
    }
}
