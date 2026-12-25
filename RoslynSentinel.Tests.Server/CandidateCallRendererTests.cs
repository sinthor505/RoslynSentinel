using System.Text.Json;

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.Resolution;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Core.Resolution;
using RoslynSentinel.Rendering;
using RoslynSentinel.Tools.Core.Hints;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class CandidateCallRendererTests
{
    private const string FilePath = "C:/x/A.cs";

    private static AmbiguousCandidate Row(bool counted, params CandidateSelection[] selections)
        => new(FilePath, 7, "method", "void Run(int)", "A", "void Run(int x)", null, counted) { Selections = selections };

    private static Dictionary<string, JsonElement> Arguments(params (string Name, object? Value)[] arguments)
        => arguments.ToDictionary(a => a.Name, a => JsonSerializer.SerializeToElement(a.Value), StringComparer.Ordinal);

    [Test]
    public void ContainerSelection_ReplacesOldSelectorsAndKeepsOtherArguments()
    {
        var row = Row(true, new CandidateSelection { ContainerName = "Ns.A" });

        var rendered = CandidateCallRenderer.RenderRow(row, "Member",
            Arguments(("reason", "look at it"), ("filePath", FilePath), ("operation", "view"), ("memberName", "Run"), ("contextSnippet", "void Run")));

        Assert.That(rendered.Call, Does.StartWith("Member(").And.Contain("containerName: \"Ns.A\"").And.Contain("operation: view")
            .And.Contain("reason: \"look at it\"").And.Contain("memberName: \"Run\"").And.Not.Contain("contextSnippet"));
        Assert.That(rendered.Selects, Is.Null);
        Assert.That(rendered.Location, Is.EqualTo(FilePath + ":7"));
        Assert.That(rendered.Symbol, Is.EqualTo("A.void Run(int)"));
    }

    [Test]
    public void ContainerSelection_UsesContainerNameOnFindReferences()
    {
        var rendered = CandidateCallRenderer.RenderRow(Row(true, new CandidateSelection { ContainerName = "A" }), "FindReferences",
            Arguments(("symbolName", "Run")));

        Assert.That(rendered.Call, Does.Contain($"{SelectorParameters.ContainerName}: \"A\""));
    }

    [Test]
    public void SignatureSelection_GoesIntoTheNameParameter()
    {
        var rendered = CandidateCallRenderer.RenderRow(Row(true, new CandidateSelection { Name = "Run(int)" }), "GetMethodSource",
            Arguments(("filePath", FilePath), ("methodName", "Run")));

        Assert.That(rendered.Call, Does.Contain("methodName: \"Run(int)\""));
        Assert.That(rendered.Selects, Is.Null);
    }

    [Test]
    public void SignatureSelection_IsSkippedByAToolThatReadsBareNamesOnly()
    {
        var row = Row(true, new CandidateSelection { Name = "Run(int)" }, new CandidateSelection { ContextSnippet = "void Run(int x)" });

        var rendered = CandidateCallRenderer.RenderRow(row, "Member", Arguments(("filePath", FilePath), ("memberName", "Run")));

        Assert.That(rendered.Call, Does.Contain("memberName: \"Run\"").And.Contain("contextSnippet: \"void Run(int x)\""));
    }

    [Test]
    public void ReadFileRow_NeverOffersContextSnippet()
    {
        var row = Row(true, new CandidateSelection { ContextSnippet = "void Run(int x)" }, new CandidateSelection { ContainerName = "A" });

        var rendered = CandidateCallRenderer.RenderRow(row, "ReadFile", Arguments(("filePath", FilePath), ("memberName", "Run")));

        Assert.That(rendered.Call, Does.Not.Contain("contextSnippet").And.Contain("containerName: \"A\""));
    }

    [Test]
    public void SelectionFilePath_ReplacesTheCallersFilePath()
    {
        var row = Row(true, new CandidateSelection { ContextSnippet = "void Run(int x)", FilePath = "C:/x/B.cs" });

        var rendered = CandidateCallRenderer.RenderRow(row, "Member", Arguments(("filePath", FilePath), ("memberName", "Run")));

        Assert.That(rendered.Call, Does.Contain("filePath: \"C:/x/B.cs\"").And.Not.Contain(FilePath));
    }

    [Test]
    public void NoUsableSelection_GivesAnOrientingReadThatDoesNotSelect()
    {
        var rendered = CandidateCallRenderer.RenderRow(Row(true), "Member", Arguments(("filePath", FilePath), ("memberName", "Run")));

        Assert.That(rendered.Selects, Is.False);
        Assert.That(rendered.Call, Does.StartWith("ReadFile(").And.Contain("startLine: 7"));
    }

    [Test]
    public void CallThatDidNotNameItsTarget_KeepsItsContainerArgument()
    {
        var rendered = CandidateCallRenderer.RenderRow(Row(true, new CandidateSelection { ContainerName = "Ns" }), "Member",
            Arguments(("filePath", FilePath), ("operation", "addMember"), ("containerName", "A")));

        Assert.That(rendered.Selects, Is.False);
    }

    [Test]
    public void NoCallContext_LeavesRowsUnchanged()
    {
        var row = Row(true, new CandidateSelection { ContainerName = "A" });

        var detail = ToolErrorDetail.ToStructuredDetail([row]);

        Assert.That(detail![0], Is.SameAs(row));
    }

    [Test]
    public void Counted_IsOnTheWireOnlyWhenFalse_AndDescriptiveFieldsAreNot()
    {
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        var counted = JsonSerializer.SerializeToElement(Row(true), options);
        var uncounted = JsonSerializer.SerializeToElement(Row(false), options);

        Assert.That(counted.TryGetProperty("counted", out _), Is.False);
        Assert.That(uncounted.GetProperty("counted").GetBoolean(), Is.False);
        Assert.That(counted.GetProperty("location").GetString(), Is.EqualTo(FilePath + ":7"));
        foreach (var key in new[] { "filePath", "line", "signature", JsonNamingPolicy.CamelCase.ConvertName(nameof(AmbiguousCandidate.ContainingType)), "contextSnippet", "lineBefore", "isTopLevel", "containingNamespace" })
        {
            Assert.That(counted.TryGetProperty(key, out _), Is.False, key);
        }
    }

    [Test]
    public void EveryTargetNameParameter_IsARealParameterOfItsTool()
    {
        foreach (var (toolName, parameter) in TargetNameParameters.All)
        {
            Assert.That(ToolCallHint.Current.TryGetParameters(toolName, out var parameters), Is.True, toolName);
            Assert.That(parameters.Select(p => p.Name), Does.Contain(parameter), toolName);
        }
    }
}
