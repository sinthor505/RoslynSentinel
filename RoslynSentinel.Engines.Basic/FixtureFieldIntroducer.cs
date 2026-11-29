using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace RoslynSentinel.Engines.Basic;

public sealed record IntroductionResult(IReadOnlyList<IntroductionPlan> Plans, IReadOnlyDictionary<DocumentId, IReadOnlyList<TextChange>> Edits, IReadOnlyList<IntroducedField> Introduced, IReadOnlyList<UnresolvedSite> Refused);

public static class FixtureFieldIntroducer
{
    public const string OldArgsPlaceholder = "{oldArgs}";
    public const string ArgPlaceholderPrefix = "{arg";
    public const string ArgPlaceholderSuffix = "}";

    public static string ArgPlaceholder(int oneBasedIndex) => ArgPlaceholderPrefix + oneBasedIndex + ArgPlaceholderSuffix;

    public static Task<IntroductionResult> PlanAsync(Solution solution, string? solutionRoot, INamedTypeSymbol oldClass, IReadOnlyList<ForwarderMethod> forwarders, IReadOnlyDictionary<string, string> initializerTemplates, Dictionary<string, string>? callSiteFixups, CancellationToken cancellationToken)
    {
        throw new NotImplementedException(); // TODO implement (Step 9)
    }
}
