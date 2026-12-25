// The DEBUG startup smoke resolve: only types the surface activates are resolved, and a failure names the class.
using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Server;

[TestFixture]
public class SmokeResolveToolTypesTests
{
    private static HashSet<string> Names(params string[] values) =>
        new(values, StringComparer.OrdinalIgnoreCase);

    [Test]
    [Category("ServerStartupHelpers")] // sentinel:auto-category
    [Category("WorkspaceTools")] // sentinel:auto-category
    public void SmokeResolve_SkipsTypesTheRunDidNotActivate()
    {
        // An empty service provider stands in for "nothing registered": if the check still tried to resolve a type
        // that wasn't in the active set it would throw, so completing without exception is the assertion.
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
