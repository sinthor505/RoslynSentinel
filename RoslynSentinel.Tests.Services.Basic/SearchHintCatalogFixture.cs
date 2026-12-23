using System.Collections.Generic;
using System.Text.Json;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Tests.Services.Basic;

// A Search schema for tests that assert "no rendered Search(...) call" in a message. With the empty fallback catalog,
// ToolCallHint renders an unknown tool as its bare name, so such a negative assertion could never fail. Installing
// this catalog makes a rendered Search(...) call possible, so the negative assertion is meaningful.
// ToolCallHint.Current is process-wide static state: tests that call Install() must be [NonParallelizable].
// Dispose resets ToolCallHint.Current to null.
// writes the process-wide ToolCallHint.Current; callers are NonParallelizable too
[NonParallelizable]
public static class SearchHintCatalogFixture
{
    private const string SearchSchema = """{"type":"object","properties":{"reason":{"type":"string"},"mode":{"type":"string","enum":["symbol","text","references"]},"query":{"type":"string"},"maxResults":{"type":"integer"}},"required":["reason","mode"]}""";

    public static IDisposable Install()
    {
        using var search = JsonDocument.Parse(SearchSchema);
        ToolCallHint.Current = ToolSignatureCatalog.FromSchemas(new[]
        {
            KeyValuePair.Create("Search", search.RootElement.Clone()),
        });
        return new CatalogReset();
    }

    private sealed class CatalogReset : IDisposable
    {
        public void Dispose() => ToolCallHint.Current = null!;
    }
}
