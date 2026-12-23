namespace RoslynSentinel.Tests;

/// <summary>
/// <c>ModelEvalAssemblySetUp</c> lives in <c>RoslynSentinel.Tests.ModelEval.Live</c> and covers only that assembly.
/// This root-namespace fixture covers the whole of this assembly, so every ModelEval test that builds an in-process
/// host (for example EditArmToolSurfaceTests, ChainEvalToolSurfaceLeanTests, RunTestOnFixtureTests and
/// StopAdherenceControlRunTestTests) gets the ambient test-host defaults, including call transcripts going to
/// call-transcripts-tests. Apply is idempotent.
/// </summary>
[SetUpFixture]
public class ModelEvalRootSetUp
{
    [OneTimeSetUp]
    public void ApplyAmbientTestHostDefaults()
    {
        RoslynSentinel.Server.Advanced.Delivery.ToolCallTranscript.UseTestHostDefaults();
        TestHostAmbientDefaults.Apply();
    }
}
