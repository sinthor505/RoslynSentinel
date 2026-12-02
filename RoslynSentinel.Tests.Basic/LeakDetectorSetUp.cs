// Global namespace on purpose - a SetUpFixture in a namespace only covers that namespace.
[SetUpFixture]
public sealed class LeakDetectorSetUp : RoslynSentinel.Tests.WorkingDirectoryLeakDetector
{
    private bool _previousStrict;

    // D15: a result that carries engine hints and was not built through ToolResultBuilder fails the test run.
    [OneTimeSetUp]
    public void TurnOnStrictHintRendering()
    {
        _previousStrict = RoslynSentinel.Common.EngineHints.HintRenderingGuard.Strict;
        RoslynSentinel.Common.EngineHints.HintRenderingGuard.Strict = true;
    }

    [OneTimeTearDown]
    public void RestoreStrictHintRendering()
    {
        RoslynSentinel.Common.EngineHints.HintRenderingGuard.Strict = _previousStrict;
    }
}
