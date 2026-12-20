using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.NotFound;
using RoslynSentinel.Engines.Advanced;
using RoslynSentinel.Engines.Core.NotFound;
using RoslynSentinel.Tests.Fakes;

namespace RoslynSentinel.Tests.Engines.Advanced;

// Not-found text of the ConvertMethodToPropertyAsync method lookup, asserted at the engine (tool route:
// ApplyMethodCodeTransform, in Tools.Experimental).
[TestFixture]
[Parallelizable(ParallelScope.All)]
public sealed class MemberTransformMissMethodTests
{
    private const string FileName = "Calc.cs";

    private const string AlienName = "Zzzqqq";

    private const string Fixture = """
        namespace Billing.Orders;

        public class OrderPricingCalculator : IPriced
        {
            public int ComputeTotal(int rate, int tax) => rate + tax;

            public int ApplyDiscount(int rate) => rate;
        }

        public interface IPriced
        {
        }
        """;

    // The near name of a file-wide lookup is a RetryTargetHint fact: FailedValue is the name asked for, CorrectedValue the candidate.
    private static void AssertRetryTarget(string message, IReadOnlyList<IEngineHint>? facts, string wanted, string candidate) =>
    RoslynSentinel.Tests.Support.NotFoundMessageAssert.RetryTarget(message, facts, wanted, candidate);

    private static void AssertNoCandidate(string message, IReadOnlyList<IEngineHint> facts, string filePath) =>
    RoslynSentinel.Tests.Support.NotFoundMessageAssert.NoCandidate(message, facts, filePath);

    private static MemberTransformEngine CreateMemberTransformEngine(InMemoryWorkspace workspace) =>
        new(workspace.Manager);

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ConvertMethodToProperty_MisspeltMethod_ThrowsNotFoundWithTheNearMethod()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var before = workspace.ReadText(FileName);
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => CreateMemberTransformEngine(workspace).ConvertMethodToPropertyAsync(workspace.PathOf(FileName), "ApplyDiscont"));
        AssertRetryTarget(ex!.Message, ex.Facts, "ApplyDiscont", "ApplyDiscount");
        Assert.That(ex.MissingTargetKind, Is.EqualTo("method"));
        Assert.That(ex.MissingTargetName, Is.EqualTo("ApplyDiscont"));
        Assert.That(workspace.ReadText(FileName), Is.EqualTo(before));
    }

    [Test]
    [Category("AdvancedRefactoringTools")]
    public async Task ConvertMethodToProperty_NoSimilarMethod_ThrowsNotFoundWithTheNoCandidateFact()
    {
        using var workspace = InMemoryWorkspace.Create((FileName, Fixture));
        var ex = await Assert.ThrowsAsync<NotFoundException>(() => CreateMemberTransformEngine(workspace).ConvertMethodToPropertyAsync(workspace.PathOf(FileName), AlienName));
        AssertNoCandidate(ex!.Message, ex.Facts, workspace.PathOf(FileName));
        Assert.That(ex.MissingTargetKind, Is.EqualTo("method"));
    }
}
