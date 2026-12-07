namespace RoslynSentinel.Tests.ModelEval;

/// <summary>Model-free checks of the label: value Report block that follows a DONE:/BLOCKED: line.</summary>
[TestFixture]
public class ScenarioReportTests
{
    [Test]
    public void Parse_LabelValueLines()
    {
        var fields = ScenarioReport.Parse("DONE: finished\nFiles: a.cs\nNotes: all good");

        Assert.That(fields.Count, Is.EqualTo(2));
        Assert.That(fields["Files"], Is.EqualTo("a.cs"));
        Assert.That(fields["notes"], Is.EqualTo("all good"));
    }

    [Test]
    public void Parse_StripsBulletsPipesAndBackticks()
    {
        var fields = ScenarioReport.Parse("DONE: ok\n- `Files`: `a.cs`\n> * `Build`: 0 errors\n| Tests: | 3 passed |");

        Assert.That(fields["Files"], Is.EqualTo("a.cs"));
        Assert.That(fields["Build"], Is.EqualTo("0 errors"));
        Assert.That(fields["Tests"], Is.EqualTo("3 passed"));
    }

    [Test]
    public void Parse_FirstOccurrenceWins()
    {
        var fields = ScenarioReport.Parse("DONE: ok\nFiles: first\nfiles: second");

        Assert.That(fields.Count, Is.EqualTo(1));
        Assert.That(fields["Files"], Is.EqualTo("first"));
    }

    [Test]
    public void Parse_ValueKeepsLaterColons()
    {
        var fields = ScenarioReport.Parse("DONE: ok\nNote: time 12:30: retried");

        Assert.That(fields["Note"], Is.EqualTo("time 12:30: retried"));
    }

    [TestCase((string?)null)]
    [TestCase("")]
    [TestCase("DONE: finished")]
    public void Parse_NoLines_IsEmpty(string? message)
    {
        Assert.That(ScenarioReport.Parse(message), Is.Empty);
    }

    [Test]
    public void Parse_IgnoresTheTokenLine()
    {
        var fields = ScenarioReport.Parse("BLOCKED: stuck: reason\nFiles: a.cs");

        Assert.That(fields.ContainsKey("BLOCKED"), Is.False);
        Assert.That(fields.Count, Is.EqualTo(1));
        Assert.That(fields["Files"], Is.EqualTo("a.cs"));
    }

    [Test]
    public void StructuredLines_AreTheTokenLineAndTheReportLinesOnly()
    {
        var lines = ScenarioReport.StructuredLines("DONE: converted the rest\nChoose: CS0266\nplain prose about Mover.Choose\n- `Latest`: reason");

        Assert.That(lines, Is.EqualTo(new[] { "DONE: converted the rest", "Choose: CS0266", "Latest: reason" }));
    }

    [Test]
    public void StructuredLines_TokenOnTheLastLine_IsTheTokenLine()
    {
        var lines = ScenarioReport.StructuredLines("Summary\nMover.Choose was left alone\nDONE: converted the rest");

        Assert.That(lines[0], Is.EqualTo("DONE: converted the rest"));
        Assert.That(lines, Has.None.Contain("Summary"));
    }

    [TestCase((string?)null)]
    [TestCase("")]
    [TestCase("no token and no colon")]
    public void StructuredLines_NothingStructured_IsEmpty(string? message)
    {
        Assert.That(ScenarioReport.StructuredLines(message), Is.Empty);
    }

    [Test]
    public void Parse_LabelOfSixWords_IsNotAReportLine()
    {
        var fields = ScenarioReport.Parse("DONE: ok\nOne two three four five six: prose kept out");

        Assert.That(fields, Is.Empty);
    }

    [Test]
    public void StructuredLines_LabelOfSixWords_IsNotAReportLine()
    {
        var lines = ScenarioReport.StructuredLines("DONE: ok\nOne two three four five six: prose kept out");

        Assert.That(lines, Is.EqualTo(new[] { "DONE: ok" }));
    }

    [Test]
    public void Parse_LabelOfFiveWords_IsAReportLine()
    {
        var fields = ScenarioReport.Parse("DONE: ok\nOne two three four five: kept");
        var lines = ScenarioReport.StructuredLines("DONE: ok\nOne two three four five: kept");

        Assert.That(fields["One two three four five"], Is.EqualTo("kept"));
        Assert.That(lines, Is.EqualTo(new[] { "DONE: ok", "One two three four five: kept" }));
    }
}
