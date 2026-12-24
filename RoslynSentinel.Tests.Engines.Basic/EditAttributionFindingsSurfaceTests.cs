using System.Text.Json;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;

using NUnit.Framework;

using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.LineEndings;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Engines.Basic;

[TestFixture]
public class EditAttributionFindingsSurfaceTests
{
    [TearDown]
    public void ResetIdentity()
    {
        OperationContext.Set(null);
    }

    private static async Task<WriteRejectedException> GateFailureAsync(string? foreignAgentId)
    {
        const string source = "namespace T;\r\npublic class A\r\n{\r\n    public int X() => 1;\r\n}\r\n";
        var dir = Path.Combine(Path.GetTempPath(), "EditAttributionFindingsSurface", Guid.NewGuid().ToString("n"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "A.cs");
            File.WriteAllText(file, source);
            var projectId = ProjectId.CreateNewId();
            var solution = new AdhocWorkspace().CurrentSolution
                .AddProject(ProjectInfo.Create(projectId, VersionStamp.Default, "Gate", "Gate", LanguageNames.CSharp,
                    metadataReferences: new[] { MetadataReference.CreateFromFile(typeof(object).Assembly.Location) }))
                .AddDocument(DocumentId.CreateNewId(projectId), "A.cs", SourceText.From(source), filePath: file);
            var stub = new StubEditAttributionLedgerProvider();
            using var manager = FakeWorkspaceManager.ReadWrite();
            manager.EolModeOverride = EolMode.Crlf;
            manager.SetTestSolution(solution);

            if (foreignAgentId != null)
            {
                stub.EditAttributions.Append(
                    file, new OperationContext(foreignAgentId, "implementer", "ReplaceSnippet", "other agent edit", 0), EditAttributionOp.Write, "hash");
            }

            OperationContext.Set(new OperationContext("agent-a", "implementer", "ReplaceSnippet", "gate failure check", 0));
            var validation = Support.Basic.TestTools.Create<ValidationEngine>(manager);
            var changes = new Dictionary<FilePathWrapper, string> { [file] = source.Replace("=> 1", "=> \"bad\"") };
            return await Assert.ThrowsAsync<WriteRejectedException>(async () => await new ValidateAndApplyService(stub).ValidateAndApplyAsync(
                validation, manager, NullLogger.Instance, changes, "EditAttributionFindingsSurfaceTest"));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Test]
    public void ErrorOtherData_IsNotLiftedToEnvelope_AndSerializesUnderErrorData()
    {
        var finding = new OtherDataItem("EditAttribution", "m", FindingSeverity.Info);
        var error = new ResultError("X", "m") { OtherData = [finding] };

        JsonElement root = Wire(new SentinelCallToolResult<object> { IsError = true, ErrorData = error });

        Assert.That(root.TryGetProperty("findings", out _), Is.False);
        Assert.That(root.TryGetProperty("otherData", out _), Is.False);
        JsonElement items = root.GetProperty("errorData").GetProperty("otherData");
        Assert.That(items.GetArrayLength(), Is.EqualTo(1));
        Assert.That(items[0].GetProperty("source").GetString(), Is.EqualTo("EditAttribution"));
    }

    [Test]
    public void NoItemsAnywhere_OmitsOtherData()
    {
        JsonElement root = Wire(new SentinelCallToolResult<object> { IsError = true, ErrorData = new ResultError("X", "m") });

        Assert.That(root.TryGetProperty("findings", out _), Is.False);
        Assert.That(root.GetProperty("errorData").TryGetProperty("otherData", out _), Is.False);
    }

    private static JsonElement Wire(SentinelCallToolResult<object> result) =>
        JsonSerializer.SerializeToElement(result, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    [Test]
    public async Task GateFailure_OnFileLastWrittenByOtherAgent_CarriesAttributionFinding()
    {
        var error = await GateFailureAsync("agent-b");

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
        var findings = error.OtherData;
        Assert.That(findings, Is.Not.Null);
        var attribution = findings!.Where(f => f.Source == "EditAttribution").ToList();
        Assert.That(attribution, Has.Count.EqualTo(1));
        Assert.That(attribution[0].Message, Does.Contain("agent-b"));

        JsonElement root = Wire(new SentinelCallToolResult<object> { IsError = true, ErrorData = ToolErrorDetail.ToResultError(error, "EditAttributionFindingsSurfaceTest") });
        Assert.That(root.GetProperty("errorData").GetProperty("otherData").EnumerateArray()
            .Count(i => i.GetProperty("source").GetString() == "EditAttribution"), Is.EqualTo(1));
    }

    [Test]
    public async Task GateFailure_WithNoForeignEntry_HasNoAttributionFinding()
    {
        var error = await GateFailureAsync(null);

        Assert.That(error.ErrorCode, Is.EqualTo(FailureCode.ValidationFailed));
        var findings = error.OtherData ?? Array.Empty<OtherDataItem>();
        Assert.That(findings.Any(f => f.Source == "EditAttribution"), Is.False);
    }
}
