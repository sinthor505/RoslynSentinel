using System.Text.Json.Nodes;

using Microsoft.Extensions.DependencyInjection;

using ModelContextProtocol.Protocol;

using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.BuildTest;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Server;

// A result carried by a thrown error skips the path and offload filters, so CallToolFailureHandler runs those steps itself.
[TestFixture]
public class CarriedResultFailureDeliveryTests
{
    private const int ErrorCount = 300;

    private string _root = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "carried-result-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Test]
    public async Task LargeCarriedResult_IsStoredWithRelativePaths()
    {
        using var workspace = new FakeWorkspaceManager(WorkspaceAccess.ReadOnly) { SolutionPath = Path.Combine(_root, "Test.sln") };
        using var services = new ServiceCollection().AddSingleton<ISolutionProvider>(workspace).BuildServiceProvider();
        var errors = Enumerable.Range(1, ErrorCount)
            .Select(i => new DiagnosticInfo(
                "CS0246", "Error", $"The type or namespace name 'Missing{i}' could not be found.",
                Path.Combine(_root, "Core", $"File{i}.cs"), i, 1, i, 2, "Core"))
            .ToList();
        var build = new BuildResult(BuildOutcome.Failed, BuildVerifyLevel.fullBuild, ["Core"], true, errors.Count, 0, errors, [], [], [], null, null, TimeSpan.Zero);

        var result = await CallToolFailureHandler.InvokeAsync(
            () => ValueTask.FromException<CallToolResult>(new BuildFailedException(build)), "FailureProbe", CancellationToken.None, services);

        var pointer = JsonNode.Parse(((TextContentBlock)result.Content.Single()).Text)!.AsObject();
        Assert.That(result.IsError, Is.True);
        Assert.That(pointer["offloaded"]!.GetValue<bool>(), Is.True);
        var resultId = pointer["resultId"]!.GetValue<string>();

        var storedFile = Directory.GetFiles(Path.Combine(_root, ".roslynsentinel", "largeresults"), $"*{resultId}.json").Single();
        var wrapper = JsonNode.Parse(File.ReadAllText(storedFile), new() { PropertyNameCaseInsensitive = true })!.AsObject();
        var stored = wrapper["data"]!["successData"]!["errors"]!.AsArray();
        Assert.That(stored, Has.Count.EqualTo(ErrorCount));
        Assert.That(stored[0]!["filePath"]!.GetValue<string>(), Is.EqualTo("Core/File1.cs"));
    }
}
