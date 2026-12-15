using Microsoft.CodeAnalysis;

using RoslynSentinel.Common.Lookup;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Services.Core.Hints;
using RoslynSentinel.Tests.Support.Basic;

namespace RoslynSentinel.Tests;

/// <summary>
/// The file-candidate lookup (<see cref="DocumentLookup.FindFileCandidates"/>) that feeds the "did you mean" text, and the
/// typed-fact builder <see cref="FileNotFoundMessage.Compose"/>. The missing paths used here sit under a
/// rooted directory that does not exist, so no disk branch fires; the disk branches are covered by the last tests.
/// </summary>
[TestFixture]
// Not parallel: the per-test temp root lives in an instance field, which parallel tests would share and delete under each other.
[Category("MessageTextSubject")] // the shared message builder's wording is the subject under test (ratchet exemption)
[Category("WorkspaceTools")] // sentinel:auto-category
public class FileNotFoundCandidatesTests
{
    private const string OrderLineSource = "public class OrderLine { }";
    private const string CustomerRepositorySource = "public class CustomerRepository { }";

    private static readonly IReadOnlyList<FileCandidate> NoCandidates = [];

    private static readonly string MissingPath = Path.Combine(Path.GetTempPath(), "no-such-dir-xyz", "OrderPricingCalculater.cs");

    private string _root = "";

    [SetUp]
    public void CreateTempRoot()
    {
        _root = Path.Combine(Path.GetTempPath(), "fnfc_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void DeleteTempRoot()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static Solution BuildSolution(params (string Name, string Source)[] extra)
    {
        var files = new List<(string name, string content)>
        {
            (OrderPricingFixture.FileName, OrderPricingFixture.Source),
            ("OrderLine.cs", OrderLineSource),
            ("CustomerRepository.cs", CustomerRepositorySource),
        };
        files.AddRange(extra.Select(e => (e.Name, e.Source)));
        return TestSolutionBuilder.CreateSolutionWithProject("TestProj", files.ToArray());
    }

    // ── FindFileCandidates (lookup path) ──────────────────────────────────────

    [Test]
    public void FindFileCandidates_MisspeltNameUnderMissingDirectory_OffersTheFixtureFileFirst()
    {
        var solution = BuildSolution();

        var candidates = DocumentLookup.FindFileCandidates(solution, MissingPath);

        Assert.That(candidates, Is.Not.Empty);
        Assert.That(candidates[0].Path, Is.EqualTo(OrderPricingFixture.FileName));
        Assert.That(candidates[0].SameFileName, Is.False);
        Assert.That(candidates[0].Distance, Is.EqualTo(1));
    }

    [Test]
    public void FindFileCandidates_UnrelatedName_ReturnsNoCandidates()
    {
        // NEGATIVE threshold gate: if this ever returns a candidate, report THRESHOLD: with the candidates and distances.
        var solution = BuildSolution();
        var requested = Path.Combine(Path.GetTempPath(), "no-such-dir-xyz", "ShippingLabelPrinter.cs");

        var candidates = DocumentLookup.FindFileCandidates(solution, requested);

        Assert.That(candidates, Is.Empty);
    }

    [Test]
    public void FindFileCandidates_SameFileNameInOtherDirectory_IsListedFirstAtDistanceZero()
    {
        var solution = BuildSolution(("OrderLines.cs", "public class OrderLines { }"));
        var requested = Path.Combine("Other", "OrderLine.cs");

        var candidates = DocumentLookup.FindFileCandidates(solution, requested);

        Assert.That(candidates, Is.Not.Empty);
        Assert.That(candidates[0].Path, Is.EqualTo("OrderLine.cs"));
        Assert.That(candidates[0].SameFileName, Is.True);
        Assert.That(candidates[0].Distance, Is.EqualTo(0));
    }

    [Test]
    public void FindFileCandidates_MaxOne_ReturnsOnlyTheNearest()
    {
        var solution = BuildSolution();

        var candidates = DocumentLookup.FindFileCandidates(solution, MissingPath, 1);

        Assert.That(candidates, Has.Count.EqualTo(1));
        Assert.That(candidates[0].Path, Is.EqualTo(OrderPricingFixture.FileName));
    }

    [Test]
    public void FindFileCandidates_DefaultCap_IsThree()
    {
        var solution = BuildSolution(
            ("OrderPricingCalculators.cs", "public class OrderPricingCalculators { }"),
            ("OrderPricingCalculatorX.cs", "public class OrderPricingCalculatorX { }"),
            ("OrderPricingCalculatorY.cs", "public class OrderPricingCalculatorY { }"),
            ("OrderPricingCalculatorZ.cs", "public class OrderPricingCalculatorZ { }"));

        var candidates = DocumentLookup.FindFileCandidates(solution, MissingPath);

        Assert.That(candidates, Has.Count.EqualTo(3));
    }

    private static FileNotFoundHintKey[] Keys(FileNotFoundText result) =>
        result.Facts.Cast<FileNotFoundHint>().Select(h => h.Key).ToArray();

    private static FileNotFoundHint[] Hints(FileNotFoundText result) => result.Facts.Cast<FileNotFoundHint>().ToArray();

    [Test]
    public void Compose_OneCandidate_CandidateFactCarriesThePathAndNamesItInTheMessage()
    {
        IReadOnlyList<FileCandidate> candidates = [new FileCandidate(OrderPricingFixture.FileName, 1, false)];

        var result = FileNotFoundMessage.Compose(MissingPath, candidates, 2);

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.Candidate }));
        Assert.That(Hints(result)[0].Path, Is.EqualTo(OrderPricingFixture.FileName));
        Assert.That(result.Message, Does.Contain(OrderPricingFixture.FileName));
        Assert.That(result.Message, Does.Contain(MissingPath));
    }

    [Test]
    public void Compose_NoCandidates_NoSimilarNameFactAndNoListingToolName()
    {
        var result = FileNotFoundMessage.Compose(MissingPath, NoCandidates, 3);

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.NoSimilarName }));
        Assert.That(Hints(result)[0].Path, Is.Null);
        Assert.That(result.Message, Does.Contain("searched 3 project(s)"));
        Assert.That(result.Message, Does.Not.Contain("ListSolutionItems"));
        Assert.That(result.Message, Does.Not.Contain("CreateFile"), "CreateFile is not offered when no file has a similar name");
    }

    [Test]
    public void Compose_CandidatePresentWithDeclaringType_CandidateFactAndDeclaringDataInMessage()
    {
        IReadOnlyList<DeclaringTypeFile> declaring = [new DeclaringTypeFile("StandardOrderPricingCalculator", OrderPricingFixture.FileName)];
        IReadOnlyList<FileCandidate> candidates = [new FileCandidate(OrderPricingFixture.FileName, 1, false)];

        var result = FileNotFoundMessage.Compose(MissingPath, candidates, 2, declaring);

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.Candidate }));
        Assert.That(result.Message, Does.Contain("StandardOrderPricingCalculator"));
        Assert.That(result.Message, Does.Contain(OrderPricingFixture.FileName));
    }

    [Test]
    public void Compose_NoCandidatesWithDeclaringType_NoSimilarNameFactAndDeclaringDataInMessage()
    {
        IReadOnlyList<DeclaringTypeFile> declaring = [new DeclaringTypeFile("StandardOrderPricingCalculator", OrderPricingFixture.FileName)];

        var result = FileNotFoundMessage.Compose(MissingPath, NoCandidates, 3, declaring);

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.NoSimilarName }));
        Assert.That(result.Message, Does.Contain("StandardOrderPricingCalculator"));
        Assert.That(result.Message, Does.Contain(OrderPricingFixture.FileName));
    }

    [Test]
    public void Compose_ExistingDirectory_IsDirectoryFact()
    {
        var directory = Path.Combine(_root, "src");
        Directory.CreateDirectory(directory);

        var result = FileNotFoundMessage.Compose(directory, NoCandidates, 2);

        Assert.That(Keys(result), Is.EqualTo(new[] { FileNotFoundHintKey.IsDirectory }));
        Assert.That(result.Message, Does.Contain(directory));
    }

    [Test]
    public void Compose_ExistingProjectFile_NoFact()
    {
        var project = Path.Combine(_root, "App.csproj");
        File.WriteAllText(project, "<Project />");

        var result = FileNotFoundMessage.Compose(project, NoCandidates, 2);

        Assert.That(result.Facts, Is.Empty);
        Assert.That(result.Message, Does.Contain(project));
    }
}
