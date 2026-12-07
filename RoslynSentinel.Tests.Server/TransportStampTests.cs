using System.Linq;
using System.Text.Json.Nodes;

using RoslynSentinel.Server.Advanced;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Coverage for <c>TransportStamp.Append</c>: the transport properties are spliced in as the last properties of a
/// JSON object's text, the spliced text still parses, and text that is not an object is returned unchanged.
/// </summary>
[TestFixture]
public class TransportStampTests
{
    private const string Body = "{\"status\":\"ok\"}";

    [Test]
    public void Append_AddsWorkspaceVersionAtTheEnd()
    {
        var result = TransportStamp.Append(Body, 7, null, null);

        var prefix = Body.Substring(0, Body.Length - 1);
        Assert.That(result, Does.StartWith(prefix));

        var obj = JsonNode.Parse(result)!.AsObject();
        Assert.That(obj.Last().Key, Is.EqualTo(TransportStamp.WorkspaceVersionKey));
        Assert.That(obj[TransportStamp.WorkspaceVersionKey]!.GetValue<int>(), Is.EqualTo(7));
        Assert.That(obj["status"]!.GetValue<string>(), Is.EqualTo("ok"));
    }

    [TestCase(true, null)]
    [TestCase(false, null)]
    [TestCase(null, "server launched with a stale binary")]
    [TestCase(null, "path \"C:\\tmp\\x\" was not found")]
    [TestCase(null, null)]
    public void Append_AddsStaleAndWarningOnlyWhenSet(bool? isServerBinaryStale, string? launchWarning)
    {
        var result = TransportStamp.Append(Body, 6, isServerBinaryStale, launchWarning);

        var obj = JsonNode.Parse(result)!.AsObject();

        Assert.That(obj.ContainsKey(TransportStamp.ServerBinaryStaleKey), Is.EqualTo(isServerBinaryStale.HasValue));
        Assert.That(obj[TransportStamp.ServerBinaryStaleKey]?.GetValue<bool>(), Is.EqualTo(isServerBinaryStale));

        Assert.That(obj.ContainsKey(TransportStamp.LaunchWarningKey), Is.EqualTo(launchWarning is not null));
        Assert.That(obj[TransportStamp.LaunchWarningKey]?.GetValue<string>(), Is.EqualTo(launchWarning));
    }

    [Test]
    public void Append_EmptyObject_IsValidJson()
    {
        var result = TransportStamp.Append("{}", 3, null, null);

        var obj = JsonNode.Parse(result)!.AsObject();
        Assert.That(obj.Count, Is.EqualTo(1));
        Assert.That(obj[TransportStamp.WorkspaceVersionKey]!.GetValue<int>(), Is.EqualTo(3));
    }

    [TestCase("plain text")]
    [TestCase("[1,2,3]")]
    [TestCase("")]
    public void Append_LeavesNonObjectTextUnchanged(string text)
    {
        var result = TransportStamp.Append(text, 1, true, "launch warning");

        Assert.That(result, Is.EqualTo(text));
    }
}
