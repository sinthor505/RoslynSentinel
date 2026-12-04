using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Tools.Basic;

// Step 7 (D27, D29, D38): facts survive the envelope and the documentation fold. Built by hand and through the documentation
// service, not through ToolResultBuilder (Step 9b deletes it).
[TestFixture]
[Category("DocumentationTools")]
public sealed class DocumentationFoldFactsTests
{
    private string _solutionRoot = "";
    private DocumentationTools _tools = null!;

    [SetUp]
    public void SetUp()
    {
        _solutionRoot = Path.Combine(Path.GetTempPath(), "DocumentationFoldFactsTests", Path.GetRandomFileName());
        Directory.CreateDirectory(_solutionRoot);
        var workspaceManager = new FakeWorkspaceManager(WorkspaceAccess.ReadOnly)
        {
            SolutionPath = Path.Combine(_solutionRoot, "Fake.slnx"),
        };
        _tools = new DocumentationTools(workspaceManager, new SentinelHostOptions { OperatingMode = OperatingMode.Production }, NullLogger<DocumentationTools>.Instance);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            Directory.Delete(_solutionRoot, recursive: true);
        }
        catch
        {
            // best effort
        }
    }

    [Test]
    public void Envelope_CarriesSuccessDataFacts()
    {
        var hint = new DocHint(DocHintKey.IdNotFound);
        var dto = new DocTrailerIdResult
        {
            Id = "plan_x",
            Facts = [hint],
            HintsRendered = true, // Removed with the setter check in Step 8.
        };

        var envelope = new SentinelCallToolResult<DocTrailerIdResult> { SuccessData = dto };

        Assert.That(envelope.Facts.Single(), Is.SameAs(hint));
    }

    [Test]
    public void Fold_CopiesResultFactsOntoError()
    {
        // A space is not a valid doc ID character, so validate fails with the InvalidDocId fact.
        var result = _tools.ProjectDocTool(reason: "fold test: validate an invalid doc id", DocAction.validate, DocType.documentation, name: "bad id!");

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.Facts.OfType<DocHint>().Select(hint => hint.Key), Does.Contain(DocHintKey.InvalidDocId));
    }
}
