using System.Text.Json;
using RoslynSentinel.Common.CallGuards;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class PayloadFailureTextTests
{
    private static string? Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        return PayloadFailureText.Read(document.RootElement);
    }

    private static string FailedRun(int durationMs) => $$"""
        {
          "isError": true,
          "hints": [ { "kind": "nextCall", "text": "rerun", "tool": "RunTest", "arguments": { "filter": "Name=A" } } ],
          "successData": {
            "durationMs": {{durationMs}},
            "detail": "one test failed",
            "failureSummary": [ { "key": "AssertionException", "count": 1 } ]
          }
        }
        """;

    [Test]
    public void SameFailureDifferentDurationReadsEqual()
    {
        var first = Read(FailedRun(10));
        var second = Read(FailedRun(9999));

        Assert.That(first, Is.Not.Null);
        Assert.That(second, Is.EqualTo(first));
    }

    [Test]
    public void ErrorSummaryCarriesDiagnosticId()
    {
        var text = Read("""{ "isError": true, "successData": { "errorSummary": [ { "id": "CS0246", "count": 2 } ] } }""");

        Assert.That(text, Does.Contain("CS0246"));
    }

    [Test]
    public void NoFieldsReturnsNull()
    {
        var text = Read("""{ "isError": true, "successData": { "durationMs": 5, "errorSummary": [] } }""");

        Assert.That(text, Is.Null);
    }
}
