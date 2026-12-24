using Microsoft.CodeAnalysis.Text;
using RoslynSentinel.Common.OperationLedger;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.EditApplication;
using RoslynSentinel.Engines.Core.Navigation;

using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Basic;

/// <summary>
/// The outcome of a MoveMember run. <paramref name = "AppliedEdits"/> holds, per EXISTING file in
/// <paramref name = "Changes"/>, the exact <see cref = "TextChange"/>s the route applied to that file's ORIGINAL text to
/// produce the proposed text (the write chokepoint passes them on as its collateral-change tripwire input, see
/// CollateralChangeGuard). A file with no entry is unchecked; a brand-new file (new-class route) has no original text
/// and so never has an entry. Null when a producer does not report edits.
/// <paramref name = "MovedMembers"/> says, per moved member, whether it was detected as static or instance and which route handled it.
/// </summary>
public record MoveMemberResult(DocumentChangeSet Changes, List<SkippedCallSite> SkippedCallSites, List<CallSiteLedgerEntry>? PendingLedgerEntries = null, string? PendingLedgerOperationName = null, List<AppliedCallSiteFixup>? AppliedFixups = null, IReadOnlyList<string>? Notes = null, IReadOnlyDictionary<FilePathWrapper, IReadOnlyList<TextChange>>? AppliedEdits = null, List<RewrittenCallSite>? RewrittenCallSites = null, IReadOnlyList<MovedMemberClassification>? MovedMembers = null) : IOperationSuccess;
