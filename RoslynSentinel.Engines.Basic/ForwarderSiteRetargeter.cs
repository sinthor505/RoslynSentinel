using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

namespace RoslynSentinel.Engines.Basic;

public sealed record IntroductionPlan(INamedTypeSymbol HolderType, INamedTypeSymbol NewEngineType, string FieldName);

public sealed record SiteEdit(DocumentId DocumentId, TextChange Change, RewrittenCallSite Row);

public sealed record SiteRetargetResult(IReadOnlyList<SiteEdit> Edits, IReadOnlyList<UnresolvedSite> Unresolved);

public static class ForwarderSiteRetargeter
{
    public static Task<SiteRetargetResult> RetargetAsync(Solution solution, string? solutionRoot, INamedTypeSymbol oldClass, IReadOnlyList<ForwarderMethod> forwarders, Dictionary<string, string>? callSiteFixups, IReadOnlyList<IntroductionPlan> plannedIntroductions, CancellationToken cancellationToken)
    {
        throw new NotImplementedException();
        // TODO implement (Step 8)
    }
}
