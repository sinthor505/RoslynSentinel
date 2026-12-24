using System.IO.Pipelines;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

/// <summary>
/// Coverage for <see cref="ToolArgumentValidator.NormalizeParameterCase"/>,
/// added after a live transcript showed a model repeatedly passing "filepath" instead of the
/// declared "filePath" across several different tools - a case-only mismatch that
/// <c>ToolArgumentValidator.SuggestClosest</c> already recognised as a certain match in its
/// "Did you mean" text, but which previously still rejected the call and cost a full round-trip.
/// There is no reason for the dispatch path to be case-sensitive about a parameter NAME (as
/// opposed to its value) when the schema itself declares only one spelling.
/// <para>
/// Runs against a real in-process <see cref="McpClient"/>/<see cref="McpServer"/> pair (the same
/// pattern as <see cref="LargeResultOffloadFilterTests"/>) rather than calling
/// <c>NormalizeParameterCase</c> directly, because the thing actually worth proving is that the
/// rename reaches the SDK's own case-sensitive argument binder and the tool runs with the REAL
/// value under the renamed key - not merely that the validator's own bookkeeping looks right.
/// </para>
/// </summary>
[TestFixture]
public class ToolArgumentCaseNormalizationTests
{
    private IHost _host = null!;
    private McpClient _client = null!;
    private string _solutionDirectory = null!;
    private IWorkspaceManager _workspace = null!;
    private string _seededFilePath = null!;

    private static readonly HashSet<string> ActiveModes = new(StringComparer.OrdinalIgnoreCase) { "Workspace" };

    // Only this test fixture's target: a single method for FindReferencesTool to resolve, so a
    // successful lookup is unambiguous proof the renamed argument actually reached the tool.
    private const string TargetMethodName = "Target";

    /// <summary>
    /// A rejection is a JSON error envelope whose <c>errorData</c> carries the <c>errorCode</c> and
    /// <c>message</c>. Assertions on the rejection kind read the code field, and assertions on the
    /// wording read the message field instead of searching the raw response text.
    /// </summary>
    private static System.Text.Json.Nodes.JsonNode? ErrorDataOf(string responseText) =>
        System.Text.Json.Nodes.JsonNode.Parse(responseText)?["errorData"];

    private static string RejectionMessage(string responseText) =>
        ErrorDataOf(responseText)?["message"]?.GetValue<string>() ?? responseText;

    private static string? RejectionErrorCode(string responseText) =>
        ErrorDataOf(responseText)?["errorCode"]?.GetValue<string>();

    [SetUp]
    public async Task SetUp()
    {
        _solutionDirectory = Path.Combine(Path.GetTempPath(), "ToolArgumentCaseNormalizationTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_solutionDirectory);

        var source = "namespace ContosoOrders.Core;" + Environment.NewLine +
                     "public class CaseNormalizationProbe" + Environment.NewLine +
                     "{" + Environment.NewLine +
                     $"    public void {TargetMethodName}() {{ }}" + Environment.NewLine +
                     $"    public void Caller() {{ {TargetMethodName}(); }}" + Environment.NewLine +
                     "}" + Environment.NewLine;

        var projectDirectory = Path.Combine(_solutionDirectory, "ContosoOrders.Core");
        Directory.CreateDirectory(projectDirectory);
        _seededFilePath = Path.Combine(projectDirectory, "CaseNormalizationProbe.cs");
        File.WriteAllText(_seededFilePath, source);

        var clientToServer = new Pipe();
        var serverToClient = new Pipe();

        var services = new ServiceCollection();
        services.AddRoslynSentinelEnginesBasic();

        var mcpBuilder = services.AddMcpServer();
        mcpBuilder.WithStreamServerTransport(clientToServer.Reader.AsStream(), serverToClient.Writer.AsStream());
        mcpBuilder.AddRoslynSentinelToolsBasic(services, LegacyModeToolset.ForModes(ActiveModes));
        services.AddWorkspaceRoles(FakeWorkspaceManager.ReadWrite());
        services.AddSingleton(new ToolCallEchoSettings(true));
        // Registered purely to give the schema-level-collision case a real tool to call - no
        // shipped RoslynSentinel tool declares two parameters that collide case-insensitively, so
        // that scenario can only be exercised against a purpose-built one.
        mcpBuilder.WithTools<CaseCollisionProbeTool>();
        // Registered to exercise enum-value repair with ambiguous case-insensitive matches.
        mcpBuilder.WithTools<EnumCaseProbeTool>();

        var hostBuilder = Host.CreateApplicationBuilder();
        foreach (var descriptor in services)
        {
            hostBuilder.Services.Add(descriptor);
        }

        _host = hostBuilder.Build();
        _workspace = _host.Services.GetRequiredService<IWorkspaceManager>();
        // Installs an in-memory ContosoOrders.Core project (no MSBuild load) and points SolutionPath at the temp directory so GetSolutionRoot() is writable.
        _workspace.SolutionPath = Path.Combine(_solutionDirectory, "ContosoOrders.sln");
        _workspace.SetTestSolution(RoslynSentinel.Tests.TestSolutionBuilder.CreateSolutionWithProject(
            "ContosoOrders.Core", Path.Combine(projectDirectory, "ContosoOrders.Core.csproj"),
            new[] { ("CaseNormalizationProbe.cs", source, _seededFilePath) }));
        _ = _host.RunAsync();

        var clientTransport = new StreamClientTransport(
            serverInput: clientToServer.Writer.AsStream(),
            serverOutput: serverToClient.Reader.AsStream(),
            loggerFactory: NullLoggerFactory.Instance);

        _client = await McpClient.CreateAsync(clientTransport, cancellationToken: TestContext.CurrentContext.CancellationToken);
    }

    [TearDown]
    public async Task TearDown()
    {
        await _client.DisposeAsync();
        await _host.StopAsync();
        _host.Dispose();
        try
        {
            Directory.Delete(_solutionDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort temp cleanup; a lingering handle must not fail the test.
        }
    }

    [Test]
    public async Task CaseOnlyMismatch_IsRenamedToDeclaredSpelling_AndToolRunsOnTheRealValue()
    {
        // "filepath" instead of the declared "filePath" - the exact mistake from the live
        // transcript that prompted this fix. If normalization did not reach the SDK's binder, this
        // call would either be rejected as an unknown parameter (post-Validate) or silently ignored
        // and FindReferencesTool would run with filePath unset, both distinguishable from the
        // assertions below.
        var result = await _client.CallToolAsync(
            "FindReferences",
            new Dictionary<string, object?>
            {
                ["reason"] = "test message",
                ["symbolName"] = TargetMethodName,
                ["kind"] = "callers",
                ["filepath"] = _seededFilePath,
            }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        var text = string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        Assert.That(result.IsError, Is.Not.True,
            $"A case-only mismatch on 'filepath' must be normalized to 'filePath' and the call must succeed. Got: {text}");
        Assert.That(text, Does.Not.Contain("Unknown parameter"),
            "The renamed key must never reach Validate's unknown-parameter check.");
        Assert.That(text, Does.Contain("Caller"),
            $"FindReferences must have actually run with the real filePath value under the renamed key, not its default. Got: {text}");
    }

    [Test]
    public async Task CanonicalNameAlreadyPresent_LeavesBothKeysAlone_AndVariantIsReportedAsUnknown()
    {
        // Both the canonical "filePath" and a case-only variant "filepath" supplied in the same
        // call. Renaming the variant on top of the canonical key would silently discard whichever
        // value the caller intended by supplying two keys - so normalization must leave this call
        // exactly as if it had never run, and Validate must reject "filepath" as an ordinary
        // unknown parameter (not silently merge or overwrite either value).
        var result = await _client.CallToolAsync(
            "FindReferences",
            new Dictionary<string, object?>
            {
                ["reason"] = "test message",
                ["symbolName"] = TargetMethodName,
                ["kind"] = "callers",
                ["filePath"] = _seededFilePath,
                ["filepath"] = "some/other/path/that/does/not/exist.cs",
            }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        var text = string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        Assert.That(result.IsError, Is.True,
            $"A duplicate case-only variant alongside the canonical key must be rejected, not silently merged. Got: {text}");
        Assert.That(RejectionErrorCode(text), Is.EqualTo(FailureCode.InvalidArgument),
            $"A rejected unknown parameter must carry the InvalidArgument code. Got: {text}");
        Assert.That(RejectionMessage(text), Does.Contain("'filepath'"),
            $"The rejection must name 'filepath' as the unrecognised parameter. Got: {text}");
    }

    [Test]
    public async Task SchemaLevelCaseCollision_IsNeverNormalized_BothSpellingsStayDistinct()
    {
        // CaseCollisionProbeTool declares both "id" and "Id" as real, distinct parameters (see
        // CaseCollisionProbeTool below). Passing an unrelated case-only variant of either ("ID")
        // must NOT be silently routed to either one - TryGetSchemaParameters excludes colliding
        // declared names from its case-insensitive lookup entirely, so this must fall straight
        // through to Validate's ordinary unknown-parameter rejection instead of guessing which of
        // the two real parameters the caller meant.
        var result = await _client.CallToolAsync(
            "CaseCollisionProbe",
            new Dictionary<string, object?>
            {
                ["reason"] = "test message",
                ["id"] = "lower",
                ["Id"] = "upper",
                ["ID"] = "should not normalize to either declared parameter",
            }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        var text = string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        Assert.That(result.IsError, Is.True,
            $"A case-only variant of two colliding declared parameters must be rejected, never silently normalized to either one. Got: {text}");
        Assert.That(RejectionErrorCode(text), Is.EqualTo(FailureCode.InvalidArgument),
            $"A rejected unknown parameter must carry the InvalidArgument code. Got: {text}");
        Assert.That(RejectionMessage(text), Does.Contain("'ID'"),
            $"The rejection must name 'ID' as the unrecognised parameter. Got: {text}");
    }

    [Test]
    public async Task ExactDeclaredCase_StillWorks_NormalizationIsANoOpWhenNothingIsWrong()
    {
        // Baseline: a call that already uses the exact declared casing must be completely
        // unaffected by the normalization pass.
        var result = await _client.CallToolAsync(
            "FindReferences",
            new Dictionary<string, object?>
            {
                ["reason"] = "test message",
                ["symbolName"] = TargetMethodName,
                ["kind"] = "callers",
                ["filePath"] = _seededFilePath,
            }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        var text = string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        Assert.That(result.IsError, Is.Not.True, $"An already-correct call must be unaffected. Got: {text}");
        Assert.That(text, Does.Contain("Caller"));
    }

    [Test]
    public async Task EnumValue_WithTwoCaseInsensitiveMatches_IsNotRepaired_AndIsRejected()
    {
        // "alpha" (lowercase) matches both "Alpha" and "ALPHA" case-insensitively, but exactly
        // neither. NormalizeEnumCase repairs only when exactly one case-insensitive match exists,
        // so this ambiguous case must not be repaired and must fall through to Validate's
        // rejection for an invalid enum value.
        var result = await _client.CallToolAsync(
            "EnumCaseProbe",
            new Dictionary<string, object?>
            {
                ["choice"] = "alpha",
            }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        var text = string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        Assert.That(result.IsError, Is.True,
            $"An ambiguous case-insensitive match must be rejected, not silently repaired. Got: {text}");
        Assert.That(RejectionErrorCode(text), Is.EqualTo(FailureCode.InvalidArgument),
            $"An invalid enum value must carry the InvalidArgument code. Got: {text}");
        Assert.That(RejectionMessage(text), Does.Contain("is not a valid value for parameter"),
            $"The rejection must indicate the value is invalid. Got: {text}");
        Assert.That(RejectionMessage(text), Does.Not.Contain("->"),
            $"The rejection must NOT contain a repair note (no '->'). Got: {text}");
    }

    [Test]
    public async Task EnumValue_ExactCase_IsUntouched_NoNote()
    {
        // "Beta" is an exact case match for one of the declared enum values. No repair is
        // needed, and no repair note should appear in the response.
        var result = await _client.CallToolAsync(
            "EnumCaseProbe",
            new Dictionary<string, object?>
            {
                ["choice"] = "Beta",
            }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        var text = string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        Assert.That(result.IsError, Is.Not.True,
            $"An exact case match must succeed. Got: {text}");
        Assert.That(text, Does.Contain("choice=Beta"),
            $"The tool must execute with the supplied exact-case value. Got: {text}");
        Assert.That(text, Does.Not.Contain("->"),
            $"An exact case match must not generate a repair note (no '->'). Got: {text}");
    }

    [Test]
    public async Task ReplaceSnippetAction_Replace_IsAcceptedAsApply_WithNote()
    {
        // "replace" is not a member of ReplaceSnippet.action (apply, validate) but is understood to
        // mean "apply". The call must run, and the repair must be reported as a plain text block
        // (not inside the JSON-escaped first block), so the apostrophes in the note stay literal.
        var result = await _client.CallToolAsync(
            "ReplaceSnippet",
            new Dictionary<string, object?>
            {
                ["reason"] = "test message",
                ["action"] = "replace",
                ["filePath"] = _seededFilePath,
                ["oldContent"] = "Target(); }",
                ["newContent"] = "Target(); } // invoked",
            }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        var text = string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        Assert.That(result.IsError, Is.Not.True,
            $"An aliased enum value must run, not be rejected. Got: {text}");
        Assert.That(text, Does.Not.Contain("Nothing was executed"),
            $"An aliased enum value must not produce the rejection wording. Got: {text}");
        Assert.That(text, Does.Contain("treated as 'apply'"),
            $"The repair must be reported as 'treated as apply'. Got: {text}");
        Assert.That(text, Does.Contain("Use 'apply' in future calls"),
            $"The repair note must tell the caller the canonical spelling. Got: {text}");
        Assert.That(await _workspace.ReadCommittedTextAsync(_seededFilePath), Does.Contain("// invoked"),
            "The edit must actually have been written under the repaired action.");
    }

    [Test]
    public async Task ReplaceSnippetAction_Unknown_RejectionListsMeaningsFromSchemaDescription()
    {
        // "zzzz" has no case-insensitive match, no alias, and no close suggestion, so the rejection
        // must fall back to the schema description of 'action' to say what each member means.
        var result = await _client.CallToolAsync(
            "ReplaceSnippet",
            new Dictionary<string, object?>
            {
                ["reason"] = "test message",
                ["action"] = "zzzz",
                ["filePath"] = _seededFilePath,
                ["oldContent"] = "Target(); }",
                ["newContent"] = "Target(); } // never applied",
            }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        var text = string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        Assert.That(result.IsError, Is.True,
            $"An unknown enum value must be rejected. Got: {text}");
        Assert.That(RejectionErrorCode(text), Is.EqualTo(FailureCode.InvalidArgument),
            $"An unknown enum value must carry the InvalidArgument code. Got: {text}");
        var message = RejectionMessage(text);
        Assert.That(message, Does.Contain("is not a valid value for parameter 'action'"),
            $"The rejection must name the invalid value and parameter. Got: {text}");
        Assert.That(message, Does.Contain("Valid values are: apply, validate"),
            $"The rejection must list the declared members. Got: {text}");
        Assert.That(message, Does.Contain("Meanings:"),
            $"With no suggestion, the rejection must append the schema description as meanings. Got: {text}");
        Assert.That(message, Does.Contain("writes the change"),
            $"The meanings must come from the real 'action' description. Got: {text}");
    }

    [Test]
    public async Task EnumValue_RejectionWithDidYouMean_DoesNotAppendMeanings()
    {
        // "aply" is one edit away from "apply", which SuggestClosest names outright. The suggestion
        // already tells the caller what to send, so the schema meanings must be suppressed.
        var result = await _client.CallToolAsync(
            "ReplaceSnippet",
            new Dictionary<string, object?>
            {
                ["reason"] = "test message",
                ["action"] = "aply",
                ["filePath"] = _seededFilePath,
                ["oldContent"] = "Target(); }",
                ["newContent"] = "Target(); } // never applied",
            }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        var text = string.Join(" ", result.Content.OfType<TextContentBlock>().Select(b => b.Text));
        Assert.That(result.IsError, Is.True,
            $"An unknown enum value must be rejected. Got: {text}");
        var message = RejectionMessage(text);
        Assert.That(RejectionErrorCode(text), Is.EqualTo(FailureCode.InvalidArgument),
            $"A one-edit typo rejection must carry the InvalidArgument code. Got: {text}");
        Assert.That(message, Does.Contain("Did you mean 'apply'"),
            $"A one-edit typo must produce a Did you mean suggestion. Got: {text}");
        Assert.That(message, Does.Not.Contain("Meanings:"),
            $"When a suggestion applies, the meanings text must not also be appended. Got: {text}");
    }

    [Test]
    public async Task McpServerStatusView_UnknownValue_IsRejectedAsInvalidArgument_AndAValidViewRuns()
    {
        var rejected = await _client.CallToolAsync(
            "McpServerStatus",
            new Dictionary<string, object?>
            {
                ["reason"] = "test message",
                ["view"] = "bogus",
            }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        var rejectedText = string.Join(" ", rejected.Content.OfType<TextContentBlock>().Select(b => b.Text));
        Assert.That(rejected.IsError, Is.True, $"An unknown view must be rejected. Got: {rejectedText}");
        Assert.That(RejectionErrorCode(rejectedText), Is.EqualTo(FailureCode.InvalidArgument),
            $"An unknown view must carry the InvalidArgument code. Got: {rejectedText}");

        // The retry the rejection points at: a declared view value runs.
        var ran = await _client.CallToolAsync(
            "McpServerStatus",
            new Dictionary<string, object?>
            {
                ["reason"] = "test message",
                ["view"] = "status",
            }!,
            cancellationToken: TestContext.CurrentContext.CancellationToken);

        var ranText = string.Join(" ", ran.Content.OfType<TextContentBlock>().Select(b => b.Text));
        Assert.That(ran.IsError, Is.Not.True, $"A declared view value must run. Got: {ranText}");
    }
}

/// <summary>
/// Test-only tool that declares two parameters colliding case-insensitively ("id" vs "Id"), so
/// <see cref="ToolArgumentCaseNormalizationTests.SchemaLevelCaseCollision_IsNeverNormalized_BothSpellingsStayDistinct"/>
/// has a real schema to exercise that scenario against. No shipped RoslynSentinel tool declares
/// colliding parameter names, so this cannot be tested against production tools.
/// </summary>
[McpServerToolType]
public class CaseCollisionProbeTool
{
    [McpServerTool(Name = "CaseCollisionProbe")]
    [System.ComponentModel.Description("Test-only tool with two case-colliding parameters, for case-normalization tests.")]
    public string CaseCollisionProbe(
        [System.ComponentModel.Description("Lowercase id parameter.")] string? id = null,
        [System.ComponentModel.Description("Uppercase-I Id parameter - a distinct parameter from 'id'.")] string? Id = null)
    {
        return $"id={id} Id={Id}";
    }
}
/// <summary>
/// Test-only enum with two case-insensitive variants of a name (Alpha and ALPHA), used to
/// exercise the ambiguous-enum-value rejection case in enum-value repair tests.
/// </summary>
public enum AmbiguousChoice
{
    Alpha,
    ALPHA,
    Beta
}
/// <summary>
/// Test-only tool that declares an enum parameter with two case-insensitive variants
/// (Alpha and ALPHA), used to exercise enum-value repair behavior in case-normalization tests.
/// </summary>
[McpServerToolType]
public class EnumCaseProbeTool
{
    [McpServerTool(Name = "EnumCaseProbe")]
    [System.ComponentModel.Description("Test-only tool for enum-value repair normalization.")]
    public string EnumCaseProbe(
        [System.ComponentModel.Description("An enum parameter with ambiguous case variants.")] AmbiguousChoice choice)
    {
        return $"choice={choice}";
    }
}
