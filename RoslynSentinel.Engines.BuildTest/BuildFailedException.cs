using RoslynSentinel.Common.BuildModel;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Common.ErrorVocabulary;
using RoslynSentinel.Common.ResultContract;

namespace RoslynSentinel.Engines.BuildTest;

/// <summary>
/// The build ran and failed. Carries the red <see cref="BuildResult"/> (BuildOutcome.Failed) so every error row is kept.
/// Maps to <see cref="FailureCode.BuildFailed"/>.
/// </summary>
public sealed class BuildFailedException : SentinelException
{
    public BuildFailedException(BuildResult result) : base(MessageFor(RequireRed(result)))
    {
        Result = result;
        Facts = result.Facts;
    }

    /// <summary>The failed build result this exception carries.</summary>
    public BuildResult Result { get; }

    public override string ErrorCode => FailureCode.BuildFailed;

    public override IHasFacts? CarriedResult => Result;

    private static BuildResult RequireRed(BuildResult result)
    {
        if (result.Outcome is not BuildOutcome.Failed)
            throw new ArgumentException("BuildFailedException needs a failed BuildResult.", nameof(result));
        return result;
    }

    private static string MessageFor(BuildResult result)
    {
        var head = $"Build failed with {result.ErrorCount} error(s).";
        return result.Detail is null ? head : $"{head} {result.Detail}";
    }
}
