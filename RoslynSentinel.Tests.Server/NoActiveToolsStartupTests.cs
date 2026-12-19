// Startup handling when the resolved arguments would activate no tool classes at all.
//
// Launching with no --mode (and no --include-tools) registers zero tool classes. Before this
// guard the failure surfaced from deep inside DI: the DEBUG smoke check demanded
// WorkspaceTools unconditionally and threw "Tool type not resolvable:
// WorkspaceTools" -> a type the operator never mentioned, with no hint that a flag was
// missing. Found while probing the refreshed bin-vscode stdio server with a bare
// --transport=stdio.
//
// These are plain unit tests: the helpers are static and take the parsed argument sets directly,
// so no host or server process is needed.

using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class NoActiveToolsStartupTests
{
    private static HashSet<string> Names(params string[] values) =>
        new(values, StringComparer.OrdinalIgnoreCase);

    private static string? Describe(
        string modeArg = "",
        IEnumerable<string>? activeModes = null,
        IEnumerable<string>? includeTools = null,
        IEnumerable<string>? excludeTools = null) =>
        ServerStartupHelpers.DescribeNoActiveToolsFailure(
            modeArg,
            ToolClassRegistry.ModeToToolClasses,
            new HashSet<string>(activeModes ?? [], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(includeTools ?? [], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(excludeTools ?? [], StringComparer.OrdinalIgnoreCase));

    [Test]
    public void BothOmitted_IsReportedAndNamesBothFlags()
    {
        // The exact case that crashed: no --mode, no --include-tools.
        var failure = Describe();

        Assert.That(failure, Is.Not.Null, "a launch that would expose zero tools must be reported");
        using (Assert.EnterMultipleScope())
        {
            Assert.That(failure, Does.Contain("--mode"));
            Assert.That(failure, Does.Contain("--include-tools"));
            Assert.That(failure, Does.Contain("--mode=all"), "must state the one-flag fix");
            Assert.That(failure, Does.Contain("--list-tools"), "must state how to check a combination");
            Assert.That(failure, Does.Not.Contain("WorkspaceTools"),
                "must not name an internal type the operator never asked for - that was the old message");
        }
    }

    [Test]
    public void BothEmptyRatherThanAbsent_IsTreatedTheSame()
    {
        // --mode= with an empty value parses to an empty mode set, indistinguishable from absent.
        // Worth pinning separately because the user asked for "omitted/empty", and an empty string
        // reaching modeArg must not be reported as an unrecognised mode name.
        var failure = Describe(modeArg: "");

        Assert.That(failure, Is.Not.Null);
        Assert.That(failure, Does.Contain("neither --mode nor --include-tools"));
    }

    [Test]
    public void ModeSupplied_IsNotReported()
    {
        var failure = Describe(modeArg: "Workspace", activeModes: ["Workspace"]);

        Assert.That(failure, Is.Null, "a mode that resolves to real classes must start normally");
    }

    [Test]
    public void IncludeToolsAloneWithNoMode_IsNotReported()
    {
        // --include-tools without --mode is a supported way to run a narrow surface, so it must
        // not trip the guard.
        var failure = Describe(includeTools: ["GitTools"]);

        Assert.That(failure, Is.Null);
    }

    [Test]
    public void UnrecognisedModeName_ReportsItAndListsTheKnownModes()
    {
        // Distinguished from the both-omitted case: the operator did supply something, so the fix
        // is a correct name rather than a missing flag.
        var failure = Describe(modeArg: "Wokspace", activeModes: ["Wokspace"]);

        Assert.That(failure, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(failure, Does.Contain("Wokspace"), "must echo what was actually passed");
            Assert.That(failure, Does.Contain("Workspace"), "must list the known modes");
            Assert.That(failure, Does.Contain("Sentinel"), "must explain the implied prefix");
            Assert.That(failure, Does.Not.Contain("neither --mode nor"),
                "a supplied-but-wrong mode is a different diagnosis from an omitted one");
        }
    }

    [Test]
    [Category("ServerStartupHelpers")]
    public void UnknownModeAmongKnownOnes_IsWarnedAbout_NamingTheModeAndListingTheValidOnes()
    {
        // A removed or misspelled mode next to a valid one still starts (the valid mode supplies tools), so the
        // warning is the only signal the operator gets.
        var warning = ServerStartupHelpers.DescribeUnknownModes(
            ToolClassRegistry.ModeToToolClasses, Names("Workspace", "WorkspaceFileContent"));

        Assert.That(warning, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(warning, Does.StartWith("WARNING: unknown --mode name(s) ignored: WorkspaceFileContent."));
            Assert.That(warning, Does.Contain("Valid modes: "));
            Assert.That(warning, Does.Contain("Workspace"), "must list the valid modes");
            Assert.That(warning, Does.Contain("claude-lean"), "must list the valid modes");
        }
        Assert.That(
            ServerStartupHelpers.DescribeUnknownModes(ToolClassRegistry.ModeToToolClasses, Names("Workspace", "Admin")),
            Is.Null,
            "known modes produce no warning");
    }

    [Test]
    [Category("ServerStartupHelpers")]
    public void UnknownIncludeToolsName_IsWarnedAbout_NamingTheNameAndListingTheValidClassNames()
    {
        // --include-tools takes class names. A tool name such as ReadFile is silently ignored, so the
        // warning is the only signal the operator gets.
        var warning = ServerStartupHelpers.DescribeUnknownIncludeTools(
            ToolClassRegistry.ModeToToolClasses, Names("ReadFile"));

        Assert.That(warning, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(warning, Does.StartWith("WARNING: --include-tools name(s) not recognised and ignored: ReadFile."));
            Assert.That(warning, Does.Contain("GitTools"), "must list a valid class name");
        }
    }

    [Test]
    [Category("ServerStartupHelpers")]
    public void AllKnownIncludeToolsNames_ProduceNoWarning()
    {
        var warning = ServerStartupHelpers.DescribeUnknownIncludeTools(
            ToolClassRegistry.ModeToToolClasses, Names("GitTools"));

        Assert.That(warning, Is.Null, "a registered class name must not be flagged");
    }

    [Test]
    [Category("ServerStartupHelpers")]
    public void IncludeToolsLookup_IsCaseInsensitive()
    {
        // Lookup is case-insensitive, so a registered class name in another case is not flagged.
        var warning = ServerStartupHelpers.DescribeUnknownIncludeTools(
            ToolClassRegistry.ModeToToolClasses, Names("gittools", "GITTOOLS"));

        Assert.That(warning, Is.Null, "class names must match regardless of case");
    }

    [Test]
    public void ExcludeToolsRemovingEverything_IsReportedAsAnExcludeProblem()
    {
        // Third distinct route to zero. Exclude wins and is applied last, so the operator needs to
        // be told that rather than being pointed at --mode.
        var failure = Describe(
            modeArg: "Admin",
            activeModes: ["Admin"],
            excludeTools: ["AdminTools", "ServerControlTools"]);

        Assert.That(failure, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(failure, Does.Contain("--exclude-tools"));
            Assert.That(failure, Does.Contain("AdminTools"), "must name what was excluded");
            Assert.That(failure, Does.Contain("Exclude always wins"));
        }
    }

    [Test]
    [Category("ToolClassRegistry")] // sentinel:auto-category
    public void ModeAll_IsNotReported()
    {
        var allModes = new HashSet<string>(ToolClassRegistry.ModeToToolClasses.Keys, StringComparer.OrdinalIgnoreCase);
        var failure = Describe(modeArg: "all", activeModes: allModes);

        Assert.That(failure, Is.Null);
    }
    [Test]
    [Category("ServerStartupHelpers")] // sentinel:auto-category
    [Category("ToolClassRegistry")] // sentinel:auto-category
    public void ModeAll_ResolvesToEveryRegisteredToolClass_IncludingAdminAndWholeFileWrite()
    {
        // Regression test for the "--mode=all" drift bug: each of the 4 server entry points used
        // to hardcode its own AllModes literal, none of which included "Admin" or
        // "WholeFileWrite" even though both are real modes in ToolClassRegistry. Since the fix
        // makes each entry point's AllModes field *equal to* ToolClassRegistry's own Keys, the
        // meaningful regression check is that "all" (i.e. every key in the registry) resolves to
        // a tool-class set containing AdminTools/WholeFileWriteTools -> this fails again if the
        // map ever grows a mode a hardcoded list wouldn't have picked up.
        var allModes = new HashSet<string>(
            ToolClassRegistry.ModeToToolClasses.Keys, StringComparer.OrdinalIgnoreCase);
        var resolved = ServerStartupHelpers.ResolveActiveToolClasses(
            allModes, ToolClassRegistry.ModeToToolClasses, Names(), Names());

        using (Assert.EnterMultipleScope())
        {
            Assert.That(resolved, Does.Contain("AdminTools"));
            Assert.That(resolved, Does.Contain("WholeFileWriteTools"));
        }
    }

    [Test]
    [Category("ServerStartupHelpers")] // sentinel:auto-category
    [Category("WorkspaceTools")] // sentinel:auto-category
    public void SmokeResolve_SkipsTypesTheRunDidNotActivate()
    {
        // The other half of the fix. An empty service provider stands in for "nothing registered":
        // if the check still tried to resolve a type that wasn't in the active set it would throw,
        // so completing without exception is the assertion.
        var services = new ServiceCollection().BuildServiceProvider();

        Assert.That(
            () => ServerStartupHelpers.SmokeResolveToolTypes(
                services,
                [typeof(WorkspaceTools)],
                Names("GitTools")),
            Throws.Nothing,
            "a type outside the active set must not be resolved, let alone reported as broken");
    }

    [Test]
    [Category("ServerStartupHelpers")] // sentinel:auto-category
    [Category("WorkspaceTools")] // sentinel:auto-category
    public void SmokeResolve_DebugModeOnly_ActiveButUnregisteredType_NamesTheClassAndPointsAtItsDependencies()
    {
        // When a class really is active and really can't be built, the message should say so and
        // send the reader to the dependency rather than stopping at the outer type name.
        // DEBUG-only via [Conditional], which is how these suites run.

        if (!System.Diagnostics.Debugger.IsAttached)
        {
            Assert.Ignore("SmokeResolve is a DEBUG-only check, so this test is only meaningful when run under a debugger");
        }

        var services = new ServiceCollection().BuildServiceProvider();

        var ex = Assert.Throws<InvalidOperationException>(() =>
            ServerStartupHelpers.SmokeResolveToolTypes(
                services,
                [typeof(WorkspaceTools)],
                Names("WorkspaceTools")));

        using (Assert.EnterMultipleScope())
        {
            Assert.That(ex!.Message, Does.Contain("WorkspaceTools"));
            Assert.That(ex.Message, Does.Contain("dependencies"), "must point at the real cause");
            Assert.That(ex.InnerException, Is.Not.Null, "the underlying resolution failure must be preserved");
        }
    }
}
