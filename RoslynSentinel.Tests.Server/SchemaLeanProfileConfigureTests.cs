// The SchemaOptions.Configure cases split from SchemaLeanProfileTests.cs: flag and environment variable resolution of
// --schema-profile, plus the two paths from the process-wide state to the served schema (a host with no pre-registered
// surface). They stay serial because their subject is the process-wide state.
using RoslynSentinel.Common.Configuration;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Server.Advanced.ToolSurface;

using static RoslynSentinel.Tests.Server.SchemaLeanProfileTests;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
[NonParallelizable] // mutates the process-wide SchemaOptions and an environment variable
public class SchemaLeanProfileConfigureTests
{
    [SetUp]
    public void SetUp() => ResetStatics();

    [TearDown]
    public void TearDown() => ResetStatics();

    private static void ResetStatics()
    {
        // The profile is process-static; reset it so each test starts from Full.
        SchemaOptions.Configure([]);
    }

    // ---- statics to served schema ----

    [Test]
    public async Task Default_WithoutFlag_IsFull()
    {
        SchemaOptions.Configure([]);
        var schemas = await ListInputSchemasAsync(null);

        Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Full));
        foreach (var schema in SchemasFor(schemas, "ReplaceSnippet"))
        {
            Assert.That(TopLevelProperties(schema), Does.Contain("returnDiff"));
        }
    }

    [Test]
    public async Task StartupLeanFlag_NoPreRegisteredSurface_HidesLeanParameters()
    {
        SchemaOptions.Configure(["--schema-profile=lean"]);
        var schemas = await ListInputSchemasAsync(null);

        foreach (var schema in SchemasFor(schemas, "ReplaceSnippet"))
        {
            var properties = TopLevelProperties(schema);
            foreach (var hidden in LeanHidden)
            {
                Assert.That(properties, Does.Not.Contain(hidden), $"ReplaceSnippet top-level properties should not carry '{hidden}' under the startup lean flag.");
            }
        }
    }

    // ---- SchemaOptions parsing ----

    [Test]
    public void Configure_Absent_LeavesProfileFull()
    {
        SchemaOptions.Configure([]);
        Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Full));
    }

    [TestCase("--schema-profile=lean")]
    [TestCase("--schema-profile=LEAN")]
    [TestCase("--schema-profile= lean ")]
    public void Configure_InlineLean_SelectsLean(string arg)
    {
        SchemaOptions.Configure([arg]);
        Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Lean));
    }

    [Test]
    public void Configure_SeparateValueForm_SelectsLean()
    {
        SchemaOptions.Configure(["--schema-profile", "lean"]);
        Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Lean));
    }

    [TestCase("--schema-profile=full")]
    [TestCase("--schema-profile=bogus")]
    [TestCase("--schema-profile=")]
    [TestCase("--schema-profile")]
    public void Configure_FullInvalidOrBare_KeepsFull_WithoutThrowing(string arg)
    {
        Assert.DoesNotThrow(() => SchemaOptions.Configure([arg]));
        Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Full));
    }

    [Test]
    public void Configure_BogusProfile_KeepsFullAndReportsOneInvalidValueProblem()
    {
        var problems = StartupSettings.ConfigureGroup(typeof(SchemaOptions), ["--schema-profile=bogus"]);

        Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Full));
        Assert.That(problems, Has.Count.EqualTo(1));
        Assert.That(problems[0].Kind, Is.EqualTo(ConfigurationProblemKind.InvalidValue));
        Assert.That(problems[0].Flag, Is.EqualTo("--schema-profile"));
        Assert.That(problems[0].RawValue, Is.EqualTo("bogus"));
    }

    [Test]
    public void Configure_BareProfileFlagFollowedByAnotherFlag_DoesNotConsumeItAsValue()
    {
        SchemaOptions.Configure(["--schema-profile", "--emit-datatags"]);
        Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Full));
        Assert.That(SchemaOptions.EmitDataTags, Is.True);
    }

    [Test]
    public void Configure_EnvironmentVariable_IsUsedWhenNoFlag_AndFlagWins()
    {
        const string envName = "ROSLYNSENTINEL_SCHEMA_PROFILE";
        var previous = Environment.GetEnvironmentVariable(envName);
        try
        {
            Environment.SetEnvironmentVariable(envName, "lean");

            SchemaOptions.Configure([]);
            Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Lean));

            SchemaOptions.Configure(["--schema-profile=full"]);
            Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Full), "The flag takes precedence over the environment variable.");

            Environment.SetEnvironmentVariable(envName, "nonsense");
            SchemaOptions.Configure([]);
            Assert.That(SchemaOptions.Profile, Is.EqualTo(SchemaProfile.Full), "An invalid environment value keeps Full.");
        }
        finally
        {
            Environment.SetEnvironmentVariable(envName, previous);
        }
    }
}
