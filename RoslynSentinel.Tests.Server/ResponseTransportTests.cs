using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

using ModelContextProtocol.Protocol;
using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Server.Advanced.Response;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Direct coverage for <c>ResponseTransport.Apply</c>: halt and stale stamps are written with halt first, a key the
/// body already carries is not stamped again, a non-JSON body is wrapped and then receives the server values, and a
/// JSON object body is spliced rather than reserialized.
/// </summary>
[TestFixture]
public class ResponseTransportTests
{
    private static readonly HaltInfo Halt = new("breaker", "too many failures", "call reset");

    private static CallToolResult ResultWith(string text) => new()
    {
        Content = [new TextContentBlock { Text = text }],
    };

    private static string TextOf(CallToolResult result) =>
        result.Content.OfType<TextContentBlock>().Single().Text;

    private static string[] KeysOf(string text) =>
        JsonDocument.Parse(text).RootElement.EnumerateObject().Select(p => p.Name).ToArray();

    [Test]
    public void Apply_HaltAndStale_WritesHaltFirst()
    {
        var transport = new ResponseTransport
        {
            Halt = Halt,
            StaleReason = "reload failed",
            StaleRecovery = "call reload",
        };
        var result = ResultWith("{\"status\":\"ok\"}");

        transport.Apply(result);

        var text = TextOf(result);
        Assert.That(KeysOf(text), Is.EqualTo(new[]
        {
            "isSessionHalted", "sessionHaltKind", "sessionHaltReason", "sessionHaltRecovery",
            "workspaceStale", "workspaceStaleReason", "workspaceStaleRecovery",
            "status",
        }));

        var obj = JsonNode.Parse(text)!.AsObject();
        Assert.That(obj["isSessionHalted"]!.GetValue<bool>(), Is.True);
        Assert.That(obj["sessionHaltKind"]!.GetValue<string>(), Is.EqualTo(Halt.Kind));
        Assert.That(obj["sessionHaltReason"]!.GetValue<string>(), Is.EqualTo(Halt.Reason));
        Assert.That(obj["sessionHaltRecovery"]!.GetValue<string>(), Is.EqualTo(Halt.Recovery));
        Assert.That(obj["workspaceStale"]!.GetValue<bool>(), Is.True);
        Assert.That(obj["workspaceStaleReason"]!.GetValue<string>(), Is.EqualTo("reload failed"));
        Assert.That(obj["workspaceStaleRecovery"]!.GetValue<string>(), Is.EqualTo("call reload"));
        Assert.That(obj["status"]!.GetValue<string>(), Is.EqualTo("ok"));
    }

    [Test]
    public void Apply_KeyAlreadyInBody_IsNotStampedAgain()
    {
        var transport = new ResponseTransport
        {
            Halt = Halt,
            StaleReason = "reload failed",
            StaleRecovery = "call reload",
        };
        var result = ResultWith("{\"isSessionHalted\":false,\"workspaceStale\":false,\"status\":\"ok\"}");

        transport.Apply(result);

        // JsonDocument keeps duplicate property names, so a second stamp would show up in the key list.
        var keys = KeysOf(TextOf(result));
        Assert.That(keys, Has.Length.EqualTo(3));
        Assert.That(keys.Count(k => k == "isSessionHalted"), Is.EqualTo(1));
        Assert.That(keys.Count(k => k == "workspaceStale"), Is.EqualTo(1));

        var root = JsonDocument.Parse(TextOf(result)).RootElement;
        Assert.That(root.GetProperty("isSessionHalted").GetBoolean(), Is.False);
        Assert.That(root.GetProperty("workspaceStale").GetBoolean(), Is.False);
        Assert.That(root.GetProperty("status").GetString(), Is.EqualTo("ok"));
    }

    [Test]
    public void Apply_NonJsonBody_IsWrappedThenServerStamped()
    {
        const string original = "plain text body";
        var transport = new ResponseTransport
        {
            Halt = Halt,
            StampServerValues = true,
            WorkspaceVersion = 12,
            IsServerBinaryStale = true,
            TakeLaunchWarning = () => "launch warning",
        };
        var result = ResultWith(original);

        transport.Apply(result);

        var text = TextOf(result);
        Assert.That(KeysOf(text), Is.EqualTo(new[]
        {
            "isSessionHalted", "sessionHaltKind", "sessionHaltReason", "sessionHaltRecovery",
            "message", "isServerBinaryStale", "launchWarning", "workspaceVersion",
        }));

        var obj = JsonNode.Parse(text)!.AsObject();
        Assert.That(obj["message"]!.GetValue<string>(), Is.EqualTo(original));
        Assert.That(obj["isSessionHalted"]!.GetValue<bool>(), Is.True);
        Assert.That(obj["sessionHaltKind"]!.GetValue<string>(), Is.EqualTo(Halt.Kind));
        Assert.That(obj["sessionHaltReason"]!.GetValue<string>(), Is.EqualTo(Halt.Reason));
        Assert.That(obj["sessionHaltRecovery"]!.GetValue<string>(), Is.EqualTo(Halt.Recovery));
        Assert.That(obj["isServerBinaryStale"]!.GetValue<bool>(), Is.True);
        Assert.That(obj["launchWarning"]!.GetValue<string>(), Is.EqualTo("launch warning"));
        Assert.That(obj["workspaceVersion"]!.GetValue<int>(), Is.EqualTo(12));
    }

    [Test]
    public void Apply_ServerValuesOnly_KeepsOriginalText()
    {
        const string original = "{   \"status\" :  \"ok\"   }";
        var transport = new ResponseTransport
        {
            StampServerValues = true,
            WorkspaceVersion = 5,
            IsServerBinaryStale = false,
        };
        var result = ResultWith(original);

        transport.Apply(result);

        var text = TextOf(result);
        var prefix = original.Substring(0, original.Length - 1);
        Assert.That(text, Does.StartWith(prefix));

        Assert.That(KeysOf(text), Is.EqualTo(new[] { "status", "isServerBinaryStale", "workspaceVersion" }));
        var obj = JsonNode.Parse(text)!.AsObject();
        Assert.That(obj["status"]!.GetValue<string>(), Is.EqualTo("ok"));
        Assert.That(obj["isServerBinaryStale"]!.GetValue<bool>(), Is.False);
        Assert.That(obj["workspaceVersion"]!.GetValue<int>(), Is.EqualTo(5));
    }
}
