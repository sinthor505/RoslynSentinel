// T8 of plan_sdk_free_below_tools.md: with the three tool-surface hooks unset, the code below Tools uses safe defaults.
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Services.Core.Hints;

namespace RoslynSentinel.Tests.Server;

// writes ActiveToolSurface.DeclaredToolSource, ToolCallHint.FallbackCatalogFactory, ToolCallHint.Current,
// ToolResultMarshaller.SdkContentPredicate: process-wide statics. TearDown restores them and clears the caches so
// later tests in the process rebuild from the real installed hooks.
[TestFixture]
[NonParallelizable]
public class ToolSurfaceHookDefaultsTests
{
    private Func<System.Reflection.Assembly[], IReadOnlyDictionary<string, string>>? _savedSource;
    private Func<ToolSignatureCatalog>? _savedFactory;
    private Func<object?, bool>? _savedPredicate;

    [SetUp]
    public void UnsetHooks()
    {
        _savedSource = ActiveToolSurface.DeclaredToolSource;
        _savedFactory = ToolCallHint.FallbackCatalogFactory;
        _savedPredicate = ToolResultMarshaller.SdkContentPredicate;

        ActiveToolSurface.DeclaredToolSource = null;
        ToolCallHint.FallbackCatalogFactory = null;
        ToolResultMarshaller.SdkContentPredicate = null;
        ToolCallHint.Current = null!; // no explicit override, so Current is the fallback
        ActiveToolSurface.ResetDeclaringClassCacheForTests();
        ToolCallHint.ResetFallbackForTests();
    }

    [TearDown]
    public void RestoreHooks()
    {
        ActiveToolSurface.DeclaredToolSource = _savedSource;
        ToolCallHint.FallbackCatalogFactory = _savedFactory;
        ToolResultMarshaller.SdkContentPredicate = _savedPredicate;
        ToolCallHint.Current = null!;
        ActiveToolSurface.ResetDeclaringClassCacheForTests();
        ToolCallHint.ResetFallbackForTests();
    }

    [Test]
    public void UnsetHooksUseSafeDefaults()
    {
        Assert.That(ActiveToolSurface.DeclaringClassByTool(), Is.Empty);
        Assert.That(ToolCallHint.Current.ToolNames, Is.Empty);

        var options = new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };
        var unknown = new object();
        Assert.That(ToolResultMarshaller.Passthrough(null, options), Is.Null);
        Assert.That(ToolResultMarshaller.Passthrough("text", options), Is.EqualTo("text"));
        Assert.That(ToolResultMarshaller.Passthrough(unknown, options), Is.Not.SameAs(unknown));
    }
}
