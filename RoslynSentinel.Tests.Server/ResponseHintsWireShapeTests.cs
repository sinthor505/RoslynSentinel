using System.Text.Json;

using NUnit.Framework;

using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Rename;
using RoslynSentinel.Server.Advanced.Delivery;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;

using Microsoft.Extensions.Logging.Abstractions;

namespace RoslynSentinel.Tests.Server;

// Wire and typed-envelope checks for the response hints slot and for RenameSymbol's typed callSites. Hints serialize as
// {kind, text} and are omitted when unset. A dry run carries neither callSites nor hints; a real rename carries the rewritten
// rows (at most five per file, the rest counted in moreCount) and exactly one DoNotRepeat hint. The rename tests run on an
// InMemoryWorkspace, so no temp directory or MSBuild load is involved.
[TestFixture]
[Category("RefactoringSignatureTools")]
public class ResponseHintsWireShapeTests
{
    private const string FixturePath = "ResponseHints/Holder.cs";

    private const string FixtureSource =
        "namespace Wire;\r\n\r\npublic class Holder\r\n{\r\n    public int Target() => 1;\r\n\r\n    public int U1() => Target();\r\n    public int U2() => Target();\r\n    public int U3() => Target();\r\n    public int U4() => Target();\r\n    public int U5() => Target();\r\n    public int U6() => Target();\r\n    public int U7() => Target();\r\n}\r\n";

    private const string TargetDocCommentId = "M:Wire.Holder.Target";

    [Test]
    public void Serialize_WithHints_EmitsKindAndText()
    {
        var result = new SentinelCallToolResult<object>
        {
            SuccessData = new { note = "ok" },
            Hints = [new ResponseHint(ResponseHintKind.DoNotRepeat, RenameLifter.AlreadyUpdatedSentence)],
        };

        var json = Wire(result);

        var hint = json.GetProperty("hints")[0];
        using (Assert.EnterMultipleScope())
        {
            Assert.That(hint.GetProperty("kind").GetString(), Is.EqualTo("DoNotRepeat"));
            Assert.That(hint.GetProperty("text").GetString(), Is.EqualTo(RenameLifter.AlreadyUpdatedSentence));
        }
    }

    [Test]
    public void Serialize_WithoutHints_OmitsHintsKey()
    {
        var result = new SentinelCallToolResult<object>
        {
            SuccessData = new { note = "ok" },
            Hints = null,
        };

        var json = Wire(result);

        Assert.That(json.TryGetProperty("hints", out _), Is.False);
    }

    [Test]
    public async Task RenameSymbol_DryRun_HasNoCallSitesAndNoHints()
    {
        using var workspace = InMemoryWorkspace.Create((FixturePath, FixtureSource));
        var impl = Support.Basic.TestTools.RefactoringSignatureService(workspace.Manager);

        var result = await ToolCall.RunAsync("test", NullLogger.Instance, () => impl.RenameSymbol("dry run rename", "InMemoryProject", TargetDocCommentId, "Renamed", dryRun: true));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(CallSites(result), Is.Null, "a dry run writes nothing, so it has no rewritten call sites");
            Assert.That(result.Hints, Is.Null, "a dry run carries no DoNotRepeat hint");
        }
    }

    [Test]
    public async Task RenameSymbol_SevenUsesInOneFile_CallSitesCapAtFive()
    {
        using var workspace = InMemoryWorkspace.Create((FixturePath, FixtureSource));
        var impl = Support.Basic.TestTools.RefactoringSignatureService(workspace.Manager);

        var result = await ToolCall.RunAsync("test", NullLogger.Instance, () => impl.RenameSymbol("rename Target", "InMemoryProject", TargetDocCommentId, "Renamed"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var group = CallSites(result)!.Single();
        using (Assert.EnterMultipleScope())
        {
            Assert.That(group.Lines, Has.Count.EqualTo(5), "at most five lines are shown per file");
            Assert.That(group.MoreCount, Is.EqualTo(3), "the declaration plus seven uses is eight rewritten lines; three are not shown");
        }
    }

    [Test]
    public async Task RenameSymbol_Real_EmitsCallSitesAndOneDoNotRepeatHint()
    {
        using var workspace = InMemoryWorkspace.Create((FixturePath, FixtureSource));
        var impl = Support.Basic.TestTools.RefactoringSignatureService(workspace.Manager);

        var result = await ToolCall.RunAsync("test", NullLogger.Instance, () => impl.RenameSymbol("rename Target", "InMemoryProject", TargetDocCommentId, "Renamed"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(CallSites(result), Is.Not.Null, "a real rename that rewrote lines carries callSites");
            Assert.That(result.Hints?.Count, Is.EqualTo(1));
            Assert.That(result.Hints?[0], Is.EqualTo(new ResponseHint(ResponseHintKind.DoNotRepeat, RenameLifter.AlreadyUpdatedSentence)));
        }
    }

    [Test]
    public async Task RenameSymbol_Real_UnderSolutionRoot_CallSitesAreRelativeForwardSlash()
    {
        using var workspace = InMemoryWorkspace.Create((FixturePath, FixtureSource));
        workspace.Manager.SolutionPath = workspace.PathOf("InMemoryProject.sln");
        var impl = Support.Basic.TestTools.RefactoringSignatureService(workspace.Manager);

        var result = await ToolCall.RunAsync("test", NullLogger.Instance, () => impl.RenameSymbol("rename Target", "InMemoryProject", TargetDocCommentId, "Renamed"));

        Assert.That(result.IsError, Is.False, result.ErrorData?.Message);
        var file = CallSites(result)!.Single().File;
        using (Assert.EnterMultipleScope())
        {
            Assert.That(Path.IsPathRooted(file), Is.False, "under the solution root the display path is relative");
            Assert.That(file, Does.Not.Contain("\\"), "display paths use forward slashes");
            Assert.That(file, Does.EndWith("ResponseHints/Holder.cs"));
        }
    }

    private static IReadOnlyList<RewrittenFileSites>? CallSites(SentinelCallToolResult<object> result) =>
        result.SuccessData?.GetType().GetProperty("CallSites")?.GetValue(result.SuccessData) as IReadOnlyList<RewrittenFileSites>;

    private static JsonElement Wire(SentinelCallToolResult<object> result)
    {
        var passthrough = ToolResultMarshaller.Passthrough(result, RoslynSentinel.Common.Envelope.WireJson.Options);
        using var document = JsonDocument.Parse((string)passthrough!);
        return document.RootElement.Clone();
    }
}
