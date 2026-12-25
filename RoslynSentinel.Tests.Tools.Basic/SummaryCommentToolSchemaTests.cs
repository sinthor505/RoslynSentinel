using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Vocabulary;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support;
using RoslynSentinel.Tools.Basic;
using System.Text.Json;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Tools.Basic;

[TestFixture]
[Parallelizable(ParallelScope.All)]
public class SummaryCommentToolSchemaTests
{
    // --- SummaryComment preferredTarget default (W15 part B) ---
    [Test]
    [Category("RefactoringExtractionDocsTools")]
    public void SummaryCommentTool_PreferredTargetParameter_IsNullableDefaultingToNull()
    {
        var parameter = typeof(RefactoringExtractionDocsTools).GetMethod(nameof(RefactoringExtractionDocsTools.SummaryCommentTool))!
            .GetParameters().Single(p => p.Name == "preferredTarget");
        Assert.That(parameter.ParameterType, Is.EqualTo(typeof(PreferredTarget?)));
        Assert.That(parameter.HasDefaultValue, Is.True);
        Assert.That(parameter.DefaultValue, Is.Null);
    }
}
