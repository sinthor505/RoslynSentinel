using RoslynSentinel.Common.Envelope;

namespace RoslynSentinel.Tests.Server;

// Startup switch for the wire shape. The selected value is static and the environment variable is process-wide,
// so the fixture must not run beside other tests that read them.
[TestFixture]
[NonParallelizable]
// writes WireShapeOptions.ShapeSetting (through Configure) and the ROSLYNSENTINEL_WIRE_SHAPE environment variable
public sealed class WireShapeOptionsTests
{
    private const string EnvVarName = "ROSLYNSENTINEL_WIRE_SHAPE";

    private string? savedEnv;

    [SetUp]
    public void SetUp()
    {
        savedEnv = Environment.GetEnvironmentVariable(EnvVarName);
        Environment.SetEnvironmentVariable(EnvVarName, null);
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(EnvVarName, savedEnv);
        WireShapeOptions.Configure([]);
    }

    [TestCase("single-data", new string[] { "--wire-shape=default" }, WireShapeKind.Default)]
    [TestCase("default", new string[] { "--wire-shape=single-data" }, WireShapeKind.SingleData)]
    [TestCase("single-data", new string[] { }, WireShapeKind.SingleData)]
    [TestCase(null, new string[] { }, WireShapeKind.Default)]
    public void Configure_FlagBeatsEnv(string? envValue, string[] args, WireShapeKind expected)
    {
        Environment.SetEnvironmentVariable(EnvVarName, envValue);

        WireShapeOptions.Configure(args);

        Assert.That(WireShapeOptions.Selected, Is.EqualTo(expected));
    }
}
