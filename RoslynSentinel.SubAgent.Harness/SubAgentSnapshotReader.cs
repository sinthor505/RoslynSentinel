using System.Text.Json;
using RoslynSentinel.Common.Envelope;
using RoslynSentinel.Common.Paging;
using RoslynSentinel.Services.SubAgent;

namespace RoslynSentinel.SubAgent.Harness;

/// <summary>Reads the child server's inline post-run <c>Build</c> and <c>RunTest</c> results (offloaded ones are first resolved by <see cref="ResolveOffloadedResult"/>).</summary>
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
    /// A child tool result over the inline-size threshold (a full-solution Build or RunTest easily
    /// is) arrives as a pointer, not data: either <c>largeResult.resultId</c> (a typed result) or
    /// <c>offloaded</c> + <c>resultId</c> (the generic backstop). The child wrote the payload to a
    /// <c>.roslynsentinel/largeresults</c> file under its solution root; this finds that file by id and
    /// returns an envelope text with an inline <c>successData</c>, so <see cref="Read"/> can parse it
    /// exactly as it parses an inline result. Returns <paramref name="toolText"/> unchanged when it is
    /// not a pointer, or when the file is missing or unreadable - the caller then reports the result as
    /// unreadable rather than guessing.
    /// </summary>
    /// <param name="toolText">Raw text of the child tool result, or null.</param>
    /// <param name="allowedRoot">The child worktree. The pointer's <c>solutionRoot</c> is used only when inside it.</param>
    public static string? ResolveOffloadedResult(string? toolText, string allowedRoot)
    {
        if (toolText is null)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(toolText);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return toolText;
            }

            string? resultId = null;
            if (TryGetPropertyIgnoreCase(root, WireKeys.LargeResult, out var large) && large.ValueKind == JsonValueKind.Object)
            {
                resultId = ReadString(large, "resultId");
            }
            else if (TryGetPropertyIgnoreCase(root, "offloaded", out var offloaded) && offloaded.ValueKind == JsonValueKind.True)
            {
                resultId = ReadString(root, "resultId");
            }

            // Letters and digits only: the id goes into a file search pattern.
            if (string.IsNullOrEmpty(resultId) || !resultId.All(char.IsAsciiLetterOrDigit))
            {
                return toolText;
            }

            var directory = Path.Combine(ResultStoreRoot(root, allowedRoot), ".roslynsentinel", "largeresults");
            var file = Directory.Exists(directory)
                ? Directory.EnumerateFiles(directory, $"largeresult_*_{resultId}.json").FirstInOrderOrDefault()
                : null;
            if (file is null)
            {
                return toolText;
            }

            using var fileDocument = JsonDocument.Parse(File.ReadAllText(file));
            if (!TryGetPropertyIgnoreCase(fileDocument.RootElement, "data", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                return toolText;
            }

            // An Envelope file (the result marshaller's store) holds the full wire envelope, successData or errorData:
            // return it whole, never wrapped as a payload.
            if (TryGetPropertyIgnoreCase(fileDocument.RootElement, "type", out var wrapperType) &&
                wrapperType.ValueKind == JsonValueKind.String &&
                string.Equals(wrapperType.GetString(), nameof(ResultWrapperType.Envelope), StringComparison.OrdinalIgnoreCase))
            {
                return data.GetRawText();
            }

            // The generic backstop stores the whole envelope; a typed large result stores the payload alone.
            return TryGetPropertyIgnoreCase(data, WireKeys.SuccessData, out _)
                ? data.GetRawText()
                : "{\"" + WireKeys.SuccessData + "\":" + data.GetRawText() + "}";
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return toolText;
        }
    }

    // The child stores results under its solution root, which is below the worktree root when the solution is in a
    // subfolder. The pointer states it; a stated root outside the worktree is ignored.
    private static string ResultStoreRoot(JsonElement pointer, string allowedRoot)
    {
        var stated = ReadString(pointer, "solutionRoot");
        if (string.IsNullOrEmpty(stated))
        {
            return allowedRoot;
        }

        var allowed = Path.GetFullPath(allowedRoot).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var full = Path.GetFullPath(stated).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return full.StartsWith(allowed + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? full : allowedRoot;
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
