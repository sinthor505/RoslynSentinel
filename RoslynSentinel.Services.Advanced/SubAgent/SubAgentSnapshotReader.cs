using System.Text.Json;
using RoslynSentinel.Common;
using RoslynSentinel.Common.Envelope;

namespace RoslynSentinel.Services.Advanced.SubAgent;

/// <summary>Reads the child server's inline post-run <c>Build</c> and <c>RunTest</c> results (offloaded ones are first resolved by <see cref="SubAgentEvalResult.ResolveOffloadedResult"/>).</summary>
public static class SubAgentSnapshotReader
{
    /// <summary>Reads the child server's post-run <c>Build</c> and <c>RunTest</c> results.</summary>
    /// <param name="buildResultJson">Raw text of the child server's <c>Build</c> tool result, or null if it was not obtained.</param>
    /// <param name="testResultJson">Raw text of the child server's <c>RunTest</c> tool result, or null when tests were not run.</param>
    public static SubAgentVerification Read(string? buildResultJson, string? testResultJson)
    {
        var notes = new List<string>();

        var buildSucceeded = false;
        var buildErrorCount = 0;
        if (buildResultJson is null)
        {
            notes.Add("The post-run build was not obtained from the child server; BuildSucceeded is false by default.");
        }
        else if (TryReadSuccessData(buildResultJson, out var buildData))
        {
            var outcome = ReadString(buildData, "outcome");
            buildSucceeded = string.Equals(outcome, "Succeeded", StringComparison.OrdinalIgnoreCase);
            buildErrorCount = ReadInt(buildData, "errorCount") ?? (buildSucceeded ? 0 : 1);
        }
        else
        {
            notes.Add(
                "The post-run build result could not be read (it was an error or was too large to return inline); " +
                "BuildSucceeded is false by default. See the child server's agent.log beside the transcript.");
        }

        var testsPassed = 0;
        var testsFailed = 0;
        string? firstFailedTestName = null;
        if (testResultJson is null)
        {
            notes.Add("Tests were not run" + (buildSucceeded ? "." : " because the build did not succeed."));
        }
        else if (TryReadSuccessData(testResultJson, out var testData))
        {
            testsPassed = ReadInt(testData, "passedCount") ?? 0;
            testsFailed = ReadInt(testData, "failedCount") ?? 0;
            firstFailedTestName = testsFailed > 0 ? ReadFirstFailedTestName(testData) : null;
        }
        else
        {
            notes.Add("The post-run test result could not be read (it was an error or timed out); test counts are zero.");
        }

        return new SubAgentVerification(buildSucceeded, buildErrorCount, testsPassed, testsFailed, firstFailedTestName, notes);
    }

    /// <summary>
    /// Finds the envelope's inline <c>successData</c>. False for a non-envelope, an envelope with no
    /// inline data (an offloaded <c>largeResult</c>), or an envelope reporting failure with no data.
    /// </summary>
    private static bool TryReadSuccessData(string envelopeJson, out JsonElement successData)
    {
        successData = default;
        try
        {
            using var document = JsonDocument.Parse(WireShapeConverter.ToDefaultShape(envelopeJson));
            if (document.RootElement.ValueKind == JsonValueKind.Object
                && TryGetPropertyIgnoreCase(document.RootElement, WireKeys.SuccessData, out var data)
                && data.ValueKind == JsonValueKind.Object)
            {
                // The document is disposed on return; clone so the caller can keep reading it.
                successData = data.Clone();
                return true;
            }
        }
        catch (JsonException)
        {
            // Not JSON at all; falls through to false.
        }

        return false;
    }

    /// <summary>
    /// Reads <c>results[0].testName</c> from a RunTest success payload. Null when <c>results</c> is absent,
    /// empty, or its first row has no string <c>testName</c>.
    /// </summary>
    private static string? ReadFirstFailedTestName(JsonElement testData)
    {
        if (!TryGetPropertyIgnoreCase(testData, "results", out var results)
            || results.ValueKind != JsonValueKind.Array
            || results.GetArrayLength() == 0)
        {
            return null;
        }

        var first = results[0];
        return first.ValueKind == JsonValueKind.Object ? ReadString(first, "testName") : null;
    }

    private static string? ReadString(JsonElement element, string name) =>
        TryGetPropertyIgnoreCase(element, name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? ReadInt(JsonElement element, string name) =>
        TryGetPropertyIgnoreCase(element, name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
            ? number
            : null;

    private static bool TryGetPropertyIgnoreCase(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

}
