using RoslynSentinel.Common;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic;
using RoslynSentinel.Services.Core;

namespace RoslynSentinel.Tests.Tools.Basic;

// Not parallel: both test assemblies set Parallelizable(ParallelScope.Fixtures), and HintRenderContext.Current is an AsyncLocal.
// It is set here from synchronous NUnit code, so each test sets and clears it in its own body; setup and teardown also reset it.
[TestFixture]
[NonParallelizable]
public class RestrictedSurfaceHintTests
{
    // ProjectDoc is declared by DocumentationTools (DocumentationTools.cs, ProjectDocTool); the allow-list below omits it.
    private static readonly HashSet<string> ActiveClasses = new() { "DocumentationTools" };
    private static readonly HashSet<string> ReadOnlyAllowList = new() { "ReadFile", "GetLargeResult" };

    [SetUp]
    public void ResetRenderContext()
    {
        HintRenderContext.Current = null;
    }

    [TearDown]
    public void ClearRenderContext()
    {
        HintRenderContext.Current = null;
    }

    [Test]
    public void Sentence_PresentOnFullSurface()
    {
        var toolName = HintRoles.Get(HintRole.DocTrailers).ToolName;
        HintRenderContext.Current = Surface(null).IsCallable;
        try
        {
            var rendered = new DocTrailerHintRendering().ApplyHints(IdNotFoundResult());

            Assert.That(rendered.Message, Does.Contain(toolName), "the sentence names the role-table tool when it is callable");
            Assert.That(rendered.HintsRendered, Is.True);
        }
        finally
        {
            HintRenderContext.Current = null;
        }
    }

    [Test]
    public void Sentence_AbsentWhenProjectDocNotCallable()
    {
        var toolName = HintRoles.Get(HintRole.DocTrailers).ToolName;
        HintRenderContext.Current = Surface(ReadOnlyAllowList).IsCallable;
        try
        {
            var rendered = new DocTrailerHintRendering().ApplyHints(IdNotFoundResult());

            Assert.That(rendered.Message, Does.Not.Contain(toolName), "the sentence must not name a tool the surface does not serve");
            Assert.That(rendered.HintsRendered, Is.True, "the hint is still consumed when its sentence is dropped");
        }
        finally
        {
            HintRenderContext.Current = null;
        }
    }

    private static ActiveToolSurface Surface(IReadOnlySet<string>? allowedToolNames) =>
        new("test", new HashSet<string>(), new HashSet<string>(), new HashSet<string>(), ActiveClasses, null, allowedToolNames);

    private static DocTrailerIdResult IdNotFoundResult() => new()
    {
        Id = "missing",
        Exists = false,
        Message = "No doc.",
        EngineHints = [new DocHint(DocHintKey.IdNotFound)],
    };
}
