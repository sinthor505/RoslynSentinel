using System.Text.Json;
using NUnit.Framework;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Rename;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;
using Microsoft.Extensions.Logging.Abstractions;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[Category("RefactoringSignatureTools")]
public class ResponseHintsSerializationTests
{
    [Test]
    public void Serialize_WithHints_EmitsKindAndText()
    {
        var result = new SentinelCallToolResult<object>
        {
            SuccessData = new { note = "ok" },
            Hints = [new ResponseHint(ResponseHintKind.DoNotRepeat, RenameLifter.AlreadyUpdatedSentence)],
        };

        var json = Wire(result);

        var hint = json.GetProperty("hints")[0];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(hint.GetProperty("kind").GetString(), Is.EqualTo("DoNotRepeat"));
            Assert.That(hint.GetProperty("text").GetString(), Is.EqualTo(RenameLifter.AlreadyUpdatedSentence));
        }
    }

    [Test]
    public void Serialize_WithoutHints_OmitsHintsKey()
    {
        var result = new SentinelCallToolResult<object>
        {
            SuccessData = new { note = "ok" },
            Hints = null,
        };

        var json = Wire(result);

        Assert.That(json.TryGetProperty("hints", out _), Is.False);
    }

    private static JsonElement Wire(SentinelCallToolResult<object> result)
    {
        var passthrough = ToolResultMarshaller.Passthrough(result, RoslynSentinel.Common.Envelope.WireJson.Options);
        using var document = JsonDocument.Parse((string)passthrough!);
        return document.RootElement.Clone();
    }
}
