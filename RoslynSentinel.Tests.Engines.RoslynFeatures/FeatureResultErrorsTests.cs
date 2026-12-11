using NUnit.Framework;
using RoslynSentinel.Common;
using RoslynSentinel.Engines.RoslynFeatures;

namespace RoslynSentinel.Tests.Engines.RoslynFeatures;

[TestFixture]
public class FeatureResultErrorsTests
{
    private const string OfferTitle = "Distinctive offer title";

    private static readonly (FeatureOutcome Outcome, string Code)[] Refusals =
    [
        (FeatureOutcome.SelectorNoMatch, ToolErrorCode.TargetIneligible),
        (FeatureOutcome.OptionsRequired, ToolErrorCode.TargetIneligible),
        (FeatureOutcome.UnsupportedChange, ToolErrorCode.TargetIneligible),
        (FeatureOutcome.PathAlreadyExists, ToolErrorCode.TargetIneligible),
        (FeatureOutcome.CaseOnlyRename, ToolErrorCode.TargetIneligible),
        (FeatureOutcome.DivergentLinkedTexts, ToolErrorCode.TargetIneligible),
        (FeatureOutcome.MemberNotFound, ToolErrorCode.TargetIneligible),
        (FeatureOutcome.SelectorAmbiguous, ToolErrorCode.Ambiguous),
        (FeatureOutcome.ProviderNotFound, ToolErrorCode.NotFound),
        (FeatureOutcome.ProviderFailed, ToolErrorCode.TargetIneligible),
    ];

    [Test]
    public void EveryRefusalOutcomeMapsToItsErrorCode()
    {
        var offers = new[] { new ActionOffer(OfferTitle, null, false) };

        using (Assert.EnterMultipleScope())
        {
            foreach (var (outcome, code) in Refusals)
            {
                var result = new FeatureResult { Outcome = outcome, Provider = ProviderKeys.InlineTemporary, Offers = offers };

                var error = FeatureResultErrors.ToResultError(result);

                Assert.That(error.ErrorCode, Is.EqualTo(code), outcome.ToString());
                Assert.That(error.StructuredDetail, Is.EquivalentTo(offers), outcome.ToString());
            }
        }
    }

    // The message text is the subject here: offers must travel in StructuredDetail, never in the message text.
    [Test]
    [Category("MessageTextSubject")]
    public void MessageHoldsNoOfferTitles()
    {
        var offers = new[] { new ActionOffer(OfferTitle, null, false) };

        using (Assert.EnterMultipleScope())
        {
            foreach (var (outcome, _) in Refusals)
            {
                var result = new FeatureResult { Outcome = outcome, Provider = ProviderKeys.InlineTemporary, Offers = offers };

                var error = FeatureResultErrors.ToResultError(result);

                Assert.That(error.Message, Does.Not.Contain(OfferTitle), outcome.ToString());
            }
        }
    }

    [TestCase(FeatureOutcome.Changed)]
    [TestCase(FeatureOutcome.NoActionOffered)]
    public void NonRefusalOutcome_IsACallerBug(FeatureOutcome outcome)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => FeatureResultErrors.ToResultError(new FeatureResult { Outcome = outcome }));
    }
}
