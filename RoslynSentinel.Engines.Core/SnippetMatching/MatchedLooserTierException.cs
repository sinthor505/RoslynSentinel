using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.Core.SnippetMatching
{
    /// <summary>
    /// A contextSnippet/oldContent matched the file only at a looser whitespace tolerance than the call accepts, so
    /// nothing was located or applied; the message lists the file's own copy-ready lines. Distinct from
    /// <see cref="NotFoundException"/> (nothing close exists) so a caller can tell "retype with the file's text"
    /// from "re-read the file". Maps to <see cref="FailureCode.MatchedLooserThanRequested"/>. Lives beside
    /// <c>SnippetErrorFormatter</c> for now; it can move to SentinelException.cs when callers migrate.
    /// </summary>
    public sealed class MatchedLooserTierException : SentinelException
    {
        public override string ErrorCode => FailureCode.MatchedLooserThanRequested;

        public MatchedLooserTierException(string message) : base(message)
        {
        }
    }
}
