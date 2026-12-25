using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.AnalyzerRules;
using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic.DeclarationEdit;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;
using RoslynSentinel.Engines.Core.Snippets;
using RoslynSentinel.Engines.Core.Support;
using RoslynSentinel.Services.Basic.Navigation;
using RoslynSentinel.Services.Core.Data;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Services.Core.Navigation;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Tests.Support.Basic.ToolServiceSets;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Tools.Basic;

[TestFixture]
[Category("WorkspaceTools")] // sentinel:auto-category
public class SearchToolKindListingDescriptionTests
{
    [Test]
    public void SearchTool_DescriptionStatesTheKindListingCap()
    {
        // Verify that the cap number is hard-coded in the description strings.
        // This test will fail if someone changes the constant without updating the description text.

        // Get the SearchSolutionTool method from SearchTools (it carries the [McpServerTool]; WorkspaceTools only delegates)
        var searchMethod = typeof(SearchTools).GetMethods()
            .First(m => m.Name == "SearchSolutionTool");

        // Get the method-level [Description] attribute
        var methodDesc = searchMethod.GetCustomAttributes(typeof(System.ComponentModel.DescriptionAttribute), inherit: false)
            .OfType<System.ComponentModel.DescriptionAttribute>()
            .First();

        var capValue = SearchTools.KindListingMaxItems.ToString();
        Assert.That(methodDesc.Description, Does.Contain(capValue), "Method [Description] must contain the cap value");
        Assert.That(methodDesc.Description, Does.Contain("narrow with query"), "Method [Description] must mention 'name filter'");

        // Get the 'query' parameter's [Description] attribute
        var queryParam = searchMethod.GetParameters().First(p => p.Name == "query");
        var queryDesc = queryParam.GetCustomAttributes(typeof(System.ComponentModel.DescriptionAttribute), inherit: false)
            .OfType<System.ComponentModel.DescriptionAttribute>()
            .First();

        Assert.That(queryDesc.Description, Does.Contain("name filter"), "query parameter [Description] must mention 'name filter'");
    }
}
