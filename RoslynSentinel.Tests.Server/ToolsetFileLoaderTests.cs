using System;
using System.IO;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class ToolsetFileLoaderTests
{
    [Test]
    public void Parse_MinimalFile_DefaultsEmptyCollections()
    {
        var definition = ToolsetFileLoader.Parse("{ \"name\": \"minimal\" }", "minimal.json");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(definition.Name, Is.EqualTo("minimal"));
            Assert.That(definition.Extends, Is.Empty);
            Assert.That(definition.Tools, Is.Empty);
            Assert.That(definition.Exclude, Is.Empty);
        }
    }

    [Test]
    public void Parse_InvalidJson_ReportsLine()
    {
        const string json = "{\n  \"name\": \"broken\",\n  \"tools\": [ \"A\" \"B\" ]\n}";

        var ex = Assert.Throws<ToolsetValidationException>(() => ToolsetFileLoader.Parse(json, "broken.json"));

        Assert.That(ex!.Problems, Has.Count.EqualTo(1));
        Assert.That(ex.Problems[0].Kind, Is.EqualTo(ToolsetProblemKind.InvalidJson));
        Assert.That(ex.Problems[0].Line, Is.EqualTo(3));
    }

    [Test]
    public void LoadFile_Missing_IsMissingFile()
    {
        var path = Path.Combine(Path.GetTempPath(), "roslynsentinel-missing-" + Guid.NewGuid().ToString("N") + ".json");

        var ex = Assert.Throws<ToolsetValidationException>(() => ToolsetFileLoader.LoadFile(path));

        Assert.That(ex!.Problems[0].Kind, Is.EqualTo(ToolsetProblemKind.MissingFile));
    }

    [Test]
    public void FromInlineList_TrimsAndDropsEmpty()
    {
        var definition = ToolsetFileLoader.FromInlineList(" A, ,B ");

        using (Assert.EnterMultipleScope())
        {
            Assert.That(definition.Name, Is.EqualTo(ToolSurfaceNames.Inline));
            Assert.That(definition.Tools, Is.EqualTo(new[] { "A", "B" }));
        }
    }

    [Test]
    public void FromInlineList_Empty_IsEmptyList()
    {
        var ex = Assert.Throws<ToolsetValidationException>(() => ToolsetFileLoader.FromInlineList(""));

        Assert.That(ex!.Problems[0].Kind, Is.EqualTo(ToolsetProblemKind.EmptyList));
    }

    [Test]
    public void LoadShipped_UnknownName_HasCandidates()
    {
        Assume.That(ToolsetFileLoader.ShippedNames, Is.Not.Empty);

        var ex = Assert.Throws<ToolsetValidationException>(() => ToolsetFileLoader.LoadShipped("claude-lea"));

        Assert.That(ex!.Problems[0].Kind, Is.EqualTo(ToolsetProblemKind.UnknownToolset));
        Assert.That(ex.Problems[0].Candidates, Does.Contain("claude-lean"));
    }
}
