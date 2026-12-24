using NUnit.Framework;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Engines.RoslynFeatures;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Engines.RoslynFeatures;

[TestFixture]
public class FeatureResultErrorsTests
{
    private const string OfferTitle = "Distinctive offer title";

    private static readonly (FeatureOutcome Outcome, string Code)[] Refusals =
    [
        (FeatureOutcome.SelectorNoMatch, FailureCode.TargetIneligible),
        (FeatureOutcome.OptionsRequired, FailureCode.TargetIneligible),
        (FeatureOutcome.UnsupportedChange, FailureCode.TargetIneligible),
        (FeatureOutcome.PathAlreadyExists, FailureCode.TargetIneligible),
        (FeatureOutcome.CaseOnlyRename, FailureCode.TargetIneligible),
        (FeatureOutcome.DivergentLinkedTexts, FailureCode.TargetIneligible),
        (FeatureOutcome.MemberNotFound, FailureCode.TargetIneligible),
        (FeatureOutcome.SelectorAmbiguous, FailureCode.Ambiguous),
        (FeatureOutcome.ProviderNotFound, FailureCode.NotFound),
        (FeatureOutcome.ProviderFailed, FailureCode.ProviderFailed),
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
