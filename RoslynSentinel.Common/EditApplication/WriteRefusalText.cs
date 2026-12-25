namespace RoslynSentinel.Common.EditApplication;

/// <summary>
/// Refusal wording shared by the write chokepoint, <see cref="WriteRefusal"/> and test fakes, so each sentence has one definition.
/// </summary>
// TODO: interim in Common (text that lower layers throw): the write refusals need typed facts before the wording can move up
public static class WriteRefusalText
{
    /// <summary>
    /// The "Next:" tail of a StaleRead refusal: re-read, repeat the edit, and wait if refused again.
    /// </summary>
    public const string StaleReadNext = "Next: re-read the changed file(s), then repeat the edit against the fresh content. If refused again, wait a moment (the server may still be syncing an external change).";

    /// <summary>
    /// The per-file reason a FoldPending refusal gives for a file that is still changing on disk.
    /// </summary>
    public const string FoldPendingReason = "changing on disk; retry in a moment";
}
