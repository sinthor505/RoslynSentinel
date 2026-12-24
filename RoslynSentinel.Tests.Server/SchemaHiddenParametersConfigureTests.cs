// The SchemaOptions.Configure cases split from SchemaHiddenParametersTests.cs: flag and environment variable resolution
// of --hide-params / ROSLYNSENTINEL_HIDE_PARAMS. They stay serial because their subject is the process-wide state.
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[NonParallelizable] // mutates the process-wide SchemaOptions (HiddenParameters) and an environment variable
public class SchemaHiddenParametersConfigureTests
{
    private const string HideParamsEnvVar = "ROSLYNSENTINEL_HIDE_PARAMS";

    [SetUp]
    public void SetUp() => ResetStatics();

    [TearDown]
    public void TearDown() => ResetStatics();

    private static void ResetStatics()
    {
        // The profile and explicit hidden list are process-static, so reset them between tests.
        SchemaOptions.Configure([]);
    }

    [Test]
    public void Configure_HideParamsFlag_SetsTheSet()
    {
        SchemaOptions.Configure(["--hide-params=validateOnApply,returnDiff"]);

        Assert.That(SchemaOptions.HiddenParameters, Is.EquivalentTo(new[] { "validateOnApply", "returnDiff" }));
        Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Full), "--hide-params does not select a profile.");
    }

    [Test]
    public void Configure_Absent_LeavesNoneHidden()
    {
        var previous = Environment.GetEnvironmentVariable(HideParamsEnvVar);
        try
        {
            Environment.SetEnvironmentVariable(HideParamsEnvVar, null);

            SchemaOptions.Configure([]);

            Assert.That(SchemaOptions.HiddenParameters, Is.Empty);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HideParamsEnvVar, previous);
        }
    }

    [Test]
    public void Configure_EnvironmentVariable_IsUsedWhenNoFlag_AndFlagWins()
    {
        var previous = Environment.GetEnvironmentVariable(HideParamsEnvVar);
        try
        {
            Environment.SetEnvironmentVariable(HideParamsEnvVar, "validateOnApply");

            SchemaOptions.Configure([]);
            Assert.That(SchemaOptions.HiddenParameters, Is.EquivalentTo(new[] { "validateOnApply" }));

            SchemaOptions.Configure(["--hide-params=returnDiff"]);
            Assert.That(SchemaOptions.HiddenParameters, Is.EquivalentTo(new[] { "returnDiff" }), "The flag takes precedence over the environment variable.");
            Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Full));
        }
        finally
        {
            Environment.SetEnvironmentVariable(HideParamsEnvVar, previous);
        }
    }
}
