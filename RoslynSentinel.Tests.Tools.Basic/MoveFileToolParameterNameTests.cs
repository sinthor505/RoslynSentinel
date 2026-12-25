using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.EditApplication;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Workspace;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Tools.Core.Envelope;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;

namespace RoslynSentinel.Tests.Tools.Basic;

[TestFixture]
[Parallelizable(ParallelScope.All)]
[Category("WholeFileWriteTools")]
public class MoveFileToolParameterNameTests
{
    private static string CamelCaseOf(string propertyName) => char.ToLowerInvariant(propertyName[0]) + propertyName[1..];

    // Reflection pin: the constants that name the parameters in findings must match the tool's real parameter and the wire (camelCase) names.
    [Test]
    public void MoveFileParameterNames_MatchTheToolsActualParameterNames()
    {
        var method = typeof(WholeFileWriteTools).GetMethod(nameof(WholeFileWriteTools.MoveFileTool));
        Assert.That(method, Is.Not.Null, "MoveFileTool exists.");
        var movesParameter = method!.GetParameters().SingleOrDefault(parameter => parameter.Name == "moves");
        Assert.That(movesParameter, Is.Not.Null, "The tool takes a parameter named moves.");
        Assert.That(movesParameter!.ParameterType, Is.EqualTo(typeof(List<FileMovePair>)));
        Assert.That(method.GetParameters().Select(parameter => parameter.Name), Does.Contain(MoveFileParameterNames.MovableSubsetOnly), "The constant names the tool's movableSubsetOnly parameter.");

        var sourceProperty = typeof(FileMovePair).GetProperty(nameof(FileMovePair.SourcePath));
        var destinationProperty = typeof(FileMovePair).GetProperty(nameof(FileMovePair.DestinationPath));
        Assert.That(sourceProperty, Is.Not.Null);
        Assert.That(destinationProperty, Is.Not.Null);
        Assert.That(CamelCaseOf(sourceProperty!.Name), Is.EqualTo(MoveFileParameterNames.SourcePath));
        Assert.That(CamelCaseOf(destinationProperty!.Name), Is.EqualTo(MoveFileParameterNames.DestinationPath));
    }
}
