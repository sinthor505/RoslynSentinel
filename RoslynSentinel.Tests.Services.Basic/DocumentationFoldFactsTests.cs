using Microsoft.Extensions.Logging.Abstractions;

using RoslynSentinel.Common;
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Engines.Basic.Docs;
using RoslynSentinel.Tests.Fakes;
using RoslynSentinel.Tools.Basic;
using RoslynSentinel.Services.Basic.Docs;
using RoslynSentinel.Tools.Core.Envelope;

namespace RoslynSentinel.Tests.Services.Basic;

// Step 7 (D27, D29, D38): facts survive the envelope and the documentation fold. Built by hand and through the documentation
// service.
[TestFixture]
[Category("DocumentationTools")]
public sealed class DocumentationFoldFactsTests
{
    private string _solutionRoot = "";
    private DocumentationService _tools = null!;

    [SetUp]
    public void SetUp()
    {
        _solutionRoot = Path.Combine(Path.GetTempPath(), "DocumentationFoldFactsTests", Path.GetRandomFileName());
        Directory.CreateDirectory(_solutionRoot);
        var workspaceManager = new FakeWorkspaceManager(WorkspaceAccess.ReadOnly)
        {
            SolutionPath = Path.Combine(_solutionRoot, "Fake.slnx"),
        };
        _tools = new DocumentationService(workspaceManager, new SentinelHostOptions { OperatingMode = OperatingMode.Production }, NullLogger<DocumentationService>.Instance);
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
        };

        var envelope = new SentinelCallToolResult<DocTrailerIdResult> { SuccessData = dto };

        Assert.That(envelope.Facts.Single(), Is.SameAs(hint));
    }

    [Test]
    public void ProjectDocTool_EngineRefusal_KeepsCodeAndFacts()
    {
        // A space is not a valid doc ID character, so the engine refuses the validate with the InvalidDocId fact.
        var result = TestCall.Run(() => _tools.ProjectDocTool(reason: "fold test: validate an invalid doc id", action: DocAction.validate, docType: DocType.documentation, name: "bad id!"));

        Assert.That(result.IsError, Is.True);
        Assert.That(result.ErrorData!.ErrorCode, Is.EqualTo(RoslynSentinel.Common.ResultContract.FailureCode.InvalidArgument));
        Assert.That(result.ErrorData.Facts.OfType<DocHint>().Select(hint => hint.Key), Does.Contain(DocHintKey.InvalidDocId));
    }
}
