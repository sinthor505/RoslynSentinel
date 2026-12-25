using System.Reflection;
using System.Text.Json;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Server.Advanced.ToolSurface;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Rendering;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Ambiguity rows leave Common raw and get their retry call on the way out: the failure handler for a thrown refusal,
/// the registered result marshaller for a returned one.
/// </summary>
[TestFixture]
[NonParallelizable] // writes ROSLYNSENTINEL_RESULT_MARSHALLER (ResultMarshallerOptions.Mode)
public class CandidateRowRenderingTests
{
    private const string ModeVariable = "ROSLYNSENTINEL_RESULT_MARSHALLER";
    private const string FilePath = "C:/x/A.cs";

    private static readonly MethodInfo AnyMethod = typeof(CandidateRowRenderingTests).GetMethod(nameof(AnyMethodTarget), BindingFlags.NonPublic | BindingFlags.Static)!;

    private string? _previousMode;

    [SetUp]
    public void SetUp()
    {
        _previousMode = Environment.GetEnvironmentVariable(ModeVariable);
        Environment.SetEnvironmentVariable(ModeVariable, null);
        OperationContext.Set(new ToolCallContext(null, null, "Member", null, 0)
        {
            Arguments = new Dictionary<string, JsonElement>
            {
                ["filePath"] = JsonSerializer.SerializeToElement(FilePath),
                ["memberName"] = JsonSerializer.SerializeToElement("Run"),
                ["operation"] = JsonSerializer.SerializeToElement("view"),
            },
        });
    }

    [TearDown]
    public void TearDown()
    {
        OperationContext.Set(null);
        Environment.SetEnvironmentVariable(ModeVariable, _previousMode);
    }

    private static void AnyMethodTarget()
    {
    }

    private static AmbiguousTargetException Refusal()
    {
        AmbiguousCandidate Row(int line, string container) =>
            new(FilePath, line, "method", "void Run()", container, "void Run()", null, true)
            {
                Selections = [new CandidateSelection { ContainerName = container }],
            };

        return new AmbiguousTargetException("two declarations", [Row(3, "Ns.A"), Row(9, "Ns.B")]);
    }

    private static IHost BuildHost()
    {
        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();
        var mcpBuilder = services.AddMcpServer();
        var surface = new ToolsetResolveResult(
            "claude-lean", ToolSurfaceSource.Inline, new HashSet<string>(StringComparer.Ordinal) { "Member" }, new HashSet<string>(StringComparer.Ordinal));
        mcpBuilder.AddRoslynSentinelToolsBasic(services, surface);
        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        return hostBuilder.Build();
    }

    private static async Task<string> ThrownWireAsync(IHost host)
    {
        var result = await CallToolFailureHandler.InvokeAsync(
            () => ValueTask.FromException<CallToolResult>(Refusal()), "Member", CancellationToken.None, host.Services);
        return result.Content.OfType<TextContentBlock>().Single().Text;
    }

    // Every "call" string in the body, in document order; the response shape around the rows is not under test.
    private static List<string> CallsIn(string wire)
    {
        using var document = JsonDocument.Parse(wire);
        var calls = new List<string>();
        Collect(document.RootElement, calls);
        return calls;

        static void Collect(JsonElement element, List<string> found)
        {
            if (element.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in element.EnumerateObject())
                {
                    if (property.Name == "call" && property.Value.ValueKind == JsonValueKind.String)
                    {
                        found.Add(property.Value.GetString()!);
                    }
                    else
                    {
                        Collect(property.Value, found);
                    }
                }
            }
            else if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in element.EnumerateArray())
                {
                    Collect(item, found);
                }
            }
        }
    }

    private static void AssertEachRowSelectsItsContainer(List<string> calls)
    {
        Assert.That(calls, Has.Count.EqualTo(2));
        Assert.That(calls[0], Does.StartWith("Member(").And.Contain("containerName: \"Ns.A\""));
        Assert.That(calls[1], Does.StartWith("Member(").And.Contain("containerName: \"Ns.B\""));
    }

    [Test]
    public async Task Thrown_RowsHaveCalls()
    {
        using var host = BuildHost();

        AssertEachRowSelectsItsContainer(CallsIn(await ThrownWireAsync(host)));
    }

    [Test]
    public async Task Returned_RowsHaveCalls()
    {
        using var host = BuildHost();
        var error = ToolErrorDetail.ToResultError(Refusal(), "Member");
        Assert.That(error.StructuredDetail!.Cast<AmbiguousCandidate>().Select(r => r.Call), Has.All.Null, "Common hands the rows over raw.");

        var marshaller = host.Services.GetRequiredService<IToolResultMarshaller>();
        var wire = await marshaller.MarshalAsync(
            "Member", AnyMethod, SentinelCallToolResult<object>.Fail(error), typeof(object), McpJsonUtilities.DefaultOptions, CancellationToken.None);

        AssertEachRowSelectsItsContainer(CallsIn((string)wire!));
    }

    [Test]
    public async Task MarshallerOff_ThrownRowsHaveCalls()
    {
        Environment.SetEnvironmentVariable(ModeVariable, "off");
        using var host = BuildHost();
        Assert.That(host.Services.GetService<IToolResultMarshaller>(), Is.Null);

        AssertEachRowSelectsItsContainer(CallsIn(await ThrownWireAsync(host)));
    }

    [Test]
    public void Fill_NoCallContext_UsesThePassedArguments()
    {
        OperationContext.Set(null);
        var rows = ToolErrorDetail.ToResultError(Refusal(), "Member").StructuredDetail!;
        var arguments = new Dictionary<string, JsonElement>
        {
            ["filePath"] = JsonSerializer.SerializeToElement(FilePath),
            ["memberName"] = JsonSerializer.SerializeToElement("Run"),
        };

        var filled = CandidateRowRendering.Fill(rows, "Member", arguments);

        Assert.That(filled, Has.Count.EqualTo(2));
        Assert.That(
            filled!.Cast<AmbiguousCandidate>().Select(row => row.Call),
            Is.EqualTo(rows.Cast<AmbiguousCandidate>().Select(row => CandidateCallRenderer.RenderRow(row, "Member", arguments).Call)));
    }
}
