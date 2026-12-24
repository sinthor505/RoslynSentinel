// T8 of plan_sdk_free_below_tools.md: with the tool-surface hook unset, the code below Tools uses safe defaults.
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Tests.Server;

// writes ToolCallHint.FallbackCatalogFactory and ToolCallHint.Current: process-wide statics. TearDown restores them
// and clears the cache so later tests in the process rebuild from the real installed hook.
[TestFixture]
[NonParallelizable]
public class ToolSurfaceHookDefaultsTests
{
    private Func<ToolSignatureCatalog>? _savedFactory;

    [SetUp]
    public void UnsetHooks()
    {
        _savedFactory = ToolCallHint.FallbackCatalogFactory;

        ToolCallHint.FallbackCatalogFactory = null;
        ToolCallHint.Current = null!; // no explicit override, so Current is the fallback
        ToolCallHint.ResetFallbackForTests();
    }

    [TearDown]
    public void RestoreHooks()
    {
        ToolCallHint.FallbackCatalogFactory = _savedFactory;
        ToolCallHint.Current = null!;
        ToolCallHint.ResetFallbackForTests();
    }

    [Test]
    public void UnsetHooksUseSafeDefaults()
    {
        Assert.That(ToolCallHint.Current.ToolNames, Is.Empty);

        var options = new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        var unknown = new object();
        Assert.That(ToolResultMarshaller.Passthrough(null, options), Is.Null);
        Assert.That(ToolResultMarshaller.Passthrough("text", options), Is.EqualTo("text"));
        Assert.That(ToolResultMarshaller.Passthrough(unknown, options), Is.Not.SameAs(unknown));
    }
}
