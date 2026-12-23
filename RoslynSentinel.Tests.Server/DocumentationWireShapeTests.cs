using System.Text.Json;

using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Docs;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Services.Basic.Docs;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

// NOTE: stays on DocumentationTools: it reflects on the tool class (typeof/nameof/GetMethod), so plan_tool_tests_codemod_retarget did not retarget it.
// D-Q125: the trailer results carry engine-only members (Facts, Outcome) that must never reach the wire.
// Each test marshals a built SentinelCallToolResult<object> through ToolResultMarshaller with the wire options and checks the
// property names of the whole JSON tree. A control property is asserted present first, so the absence check is not vacuous.
[TestFixture]
[Category("DocumentationTools")]
public sealed class DocumentationWireShapeTests
{
    private static readonly string[] EngineOnlyNames = ["facts", "outcome"];

    [Test]
    public async Task WireShape_DocTrailerScanResult_OmitsFactsAndOutcome()
    {
        var core = new DocTrailerScanResult { DocsScanned = 3, Outcome = DocumentationOutcome.Scanned };
        var built = Build(core);

        var names = await MarshalPropertyNamesAsync(built);

        Assert.That(names, Does.Contain("docsScanned"), "control property must be on the wire");
        foreach (var engineOnly in EngineOnlyNames)
        {
            Assert.That(names, Does.Not.Contain(engineOnly));
        }
    }

    [Test]
    public async Task WireShape_DocTrailerIdResult_OmitsFactsAndOutcome()
    {
        // IdNotFound stays a fact on a success result; the hint itself is rendered by the marshaller, not by the builder.
        var core = new DocTrailerIdResult
        {
            Id = "order-pricing-plan",
            Outcome = DocumentationOutcome.IdNotFound,
            Facts = [new DocHint(DocHintKey.IdNotFound)],
        };
        var built = Build(core);
        Assert.That(built.IsError, Is.False);
        Assert.That(((DocTrailerIdResult)built.SuccessData!).Facts.OfType<DocHint>().Select(hint => hint.Key), Does.Contain(DocHintKey.IdNotFound), "precondition: the fact is on the result");

        var names = await MarshalPropertyNamesAsync(built);

        Assert.That(names, Does.Contain("id"), "control property must be on the wire");
        foreach (var engineOnly in EngineOnlyNames)
        {
            Assert.That(names, Does.Not.Contain(engineOnly));
        }
    }

    [Test]
    public async Task WireShape_DocCloseResult_OmitsFactsAndOutcome()
    {
        // A CloseIdNotFound fact with Error null would make the result an error, which has no id on the wire, so this case uses
        // IdNotFound, which keeps the result a success.
        var core = new DocCloseResult
        {
            Id = "order-pricing-plan",
            Outcome = DocumentationOutcome.Closed,
            Facts = [new DocHint(DocHintKey.IdNotFound)],
        };
        var built = Build(core);
        Assert.That(built.IsError, Is.False);
        Assert.That(((DocCloseResult)built.SuccessData!).Facts.OfType<DocHint>().Select(hint => hint.Key), Does.Contain(DocHintKey.IdNotFound), "precondition: the fact is on the result");

        var names = await MarshalPropertyNamesAsync(built);

        Assert.That(names, Does.Contain("id"), "control property must be on the wire");
        foreach (var engineOnly in EngineOnlyNames)
        {
            Assert.That(names, Does.Not.Contain(engineOnly));
        }
    }

    private static SentinelCallToolResult<object> Build(object core)
    {
        var error = DocumentationService.Fold(core);
        return error is null
            ? new SentinelCallToolResult<object> { IsError = false, SuccessData = core }
            : new SentinelCallToolResult<object> { IsError = true, ErrorData = error };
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
            RoslynSentinel.Common.Envelope.WireJson.Options,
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
