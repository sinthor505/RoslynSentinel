using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.CallContext;
using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tests.Support.Basic;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Tools.Core;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Services.Basic.FileEdits;
using RoslynSentinel.Services.Basic.Refactoring;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Tools.Basic;

[TestFixture]
public class TagTestCategoriesToolSchemaTests
{
    [Test]
    [Description("framework is the closed TestCategoryFramework enum (default Auto) serialized by name, so the schema lists the valid values")]
    [Category("TestCategoryFramework")] // sentinel:auto-category
    [Category("TestCategoryTaggingTools")] // sentinel:auto-category
    public void FrameworkParameter_IsAStringNamedEnumDefaultingToAuto()
    {
        var parameter = typeof(TestCategoryTaggingTools).GetMethod(nameof(TestCategoryTaggingTools.TagTestCategoriesTool))!
            .GetParameters().Single(p => p.Name == "framework");

        Assert.That(parameter.ParameterType, Is.EqualTo(typeof(TestCategoryFramework)));
        Assert.That(parameter.HasDefaultValue, Is.True);
        Assert.That(parameter.DefaultValue, Is.EqualTo(TestCategoryFramework.Auto));
        Assert.That(
            Enum.GetNames<TestCategoryFramework>(),
            Is.EqualTo(new[] { "Auto", "NUnit", "XUnit", "MSTest" }));
        Assert.That(JsonSerializer.Serialize(TestCategoryFramework.NUnit), Is.EqualTo("\"NUnit\""));
        Assert.That(JsonSerializer.Deserialize<TestCategoryFramework>("\"xunit\""), Is.EqualTo(TestCategoryFramework.XUnit),
            "the converter binds names case-insensitively once an argument reaches it");
    }

    [Test]
    [Description("The tool is declared with McpServerTool under the TagTestCategories name")]
    [Category("TestCategoryTaggingTools")] // sentinel:auto-category
    public void Tool_IsDeclaredUnderItsToolName()
    {
        var method = typeof(TestCategoryTaggingTools).GetMethod(nameof(TestCategoryTaggingTools.TagTestCategoriesTool));
        var attribute = (ModelContextProtocol.Server.McpServerToolAttribute?)Attribute.GetCustomAttribute(
            method!, typeof(ModelContextProtocol.Server.McpServerToolAttribute));

        Assert.That(attribute, Is.Not.Null);
        Assert.That(attribute!.Name, Is.EqualTo("TagTestCategories"));
    }
}
