using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic.Docs;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Tools.Basic;

// D-Q125: the trailer results carry engine-only members (Facts, HintsRendered, Outcome) that must never reach the wire.
// Each test marshals a built SentinelCallToolResult<object> through ToolResultMarshaller with the wire options and checks the
// property names of the whole JSON tree. A control property is asserted present first, so the absence check is not vacuous.
[TestFixture]
[Category("DocumentationTools")]
public sealed class DocumentationWireShapeTests
{
    private static readonly string[] EngineOnlyNames = ["facts", "hintsRendered", "outcome"];
    // TODO test names below still say "EngineHints" (now Facts); rename when HintsRendered is removed (plan_render_hints_at_top_layer Step 9b)

    [Test]
    public async Task WireShape_DocTrailerScanResult_OmitsEngineHintsHintsRenderedOutcome()
    {
        var core = new DocTrailerScanResult { DocsScanned = 3, Outcome = DocumentationOutcome.Scanned };
        var built = ToolResultBuilder.Build(core, DocumentationService.Fold);

        var names = await MarshalPropertyNamesAsync(built);

        Assert.That(names, Does.Contain("docsScanned"), "control property must be on the wire");
        foreach (var engineOnly in EngineOnlyNames)
        {
            Assert.That(names, Does.Not.Contain(engineOnly));
        }
    }

    [Test]
    public async Task WireShape_DocTrailerIdResult_OmitsEngineHintsHintsRenderedOutcome()
    {
        // IdNotFound renders into Message with Error left null, so the result is a success and HintsRendered is set.
        var core = new DocTrailerIdResult
        {
            Id = "order-pricing-plan",
            Outcome = DocumentationOutcome.IdNotFound,
            Facts = [new DocHint(DocHintKey.IdNotFound)],
        };
        var built = ToolResultBuilder.Build(core, DocumentationService.Fold);
        Assert.That(built.IsError, Is.False);
        Assert.That(((DocTrailerIdResult)built.SuccessData!).HintsRendered, Is.True, "precondition: the hint was rendered");

        var names = await MarshalPropertyNamesAsync(built);

        Assert.That(names, Does.Contain("id"), "control property must be on the wire");
        foreach (var engineOnly in EngineOnlyNames)
        {
            Assert.That(names, Does.Not.Contain(engineOnly));
        }
    }

    [Test]
    public async Task WireShape_DocCloseResult_OmitsEngineHintsHintsRenderedOutcome()
    {
        // The close renderer only turns CloseIdNotFound and InvalidDocId into Error text. A CloseIdNotFound fact with Error null
        // would make the result an error, which has no id on the wire, so this case uses IdNotFound: the close renderer does not
        // match it, the result stays a success, and HintsRendered is still set.
        var core = new DocCloseResult
        {
            Id = "order-pricing-plan",
            Outcome = DocumentationOutcome.Closed,
            Facts = [new DocHint(DocHintKey.IdNotFound)],
        };
        var built = ToolResultBuilder.Build(core, DocumentationService.Fold);
        Assert.That(built.IsError, Is.False);
        Assert.That(((DocCloseResult)built.SuccessData!).HintsRendered, Is.True, "precondition: the hint pass ran");

        var names = await MarshalPropertyNamesAsync(built);

        Assert.That(names, Does.Contain("id"), "control property must be on the wire");
        foreach (var engineOnly in EngineOnlyNames)
        {
            Assert.That(names, Does.Not.Contain(engineOnly));
        }
    }

    private static async Task<HashSet<string>> MarshalPropertyNamesAsync(SentinelCallToolResult<object> result)
    {
        var marshaller = new ToolResultMarshaller(NullLogger<ToolResultMarshaller>.Instance);
        var method = typeof(DocumentationTools).GetMethod(nameof(DocumentationTools.ProjectDocTool))!;

        var marshalled = await marshaller.MarshalAsync(
            "ProjectDoc",
            method,
            result,
            typeof(SentinelCallToolResult<object>),
            SentinelToolFactory.WireSerializerOptions,
            CancellationToken.None);

        Assert.That(marshalled, Is.InstanceOf<string>());
        using var document = JsonDocument.Parse((string)marshalled!);
        var names = new HashSet<string>();
        CollectPropertyNames(document.RootElement, names);
        return names;
    }

    private static void CollectPropertyNames(JsonElement element, HashSet<string> names)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    names.Add(property.Name);
                    CollectPropertyNames(property.Value, names);
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    CollectPropertyNames(item, names);
                }

                break;
        }
    }
}
