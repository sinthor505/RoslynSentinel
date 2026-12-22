using Microsoft.Extensions.Logging.Abstractions;
using RoslynSentinel.Common.WorkspaceManagement;
using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests;

[TestFixture]
public class WorkspaceReloadFailureTests
{
    private PersistentWorkspaceManager? _lazyManager;

    // Built on first use: the Sanitize cases need no manager.
    private PersistentWorkspaceManager Manager => _lazyManager ??= Support.Basic.TestEngines.PersistentWorkspaceManager(NullLogger<IWorkspaceManager>.Instance);

    [TearDown]
    public void TearDown()
    {
        _lazyManager?.Dispose();
        _lazyManager = null;
    }

    [TestCase(@"C:\Users\x\proj\Foo.csproj", "Foo.csproj")]
    [TestCase("/home/u/src/Foo.sln", "Foo.sln")]
    [TestCase("first line\nsecond line\r\nthird", "first line")]
    [TestCase("\n\r\n  second  ", "second")]
    [TestCase("alpha   beta\t\tgamma", "alpha beta gamma")]
    [TestCase(null, "unknown")]
    [TestCase("", "unknown")]
    [TestCase("   \t  ", "unknown")]
    [TestCase(@"C:\Program Files\My App\Foo.dll", "Foo.dll")]
    [TestCase(@"Could not find file 'C:\Users\x y\My Project\Foo.cs'.", "Could not find file 'Foo.cs'.")]
    [TestCase(@"\\server\share name\dir\Foo.cs", "Foo.cs")]
    [TestCase("/home/u/my src/Foo.sln", "Foo.sln")]
    [TestCase(@"Access to the path 'C:\Users\O'Brien\proj\Foo.cs' is denied.", "Access to the path 'Foo.cs' is denied.")]
    [TestCase(@"C:\a b\Foo.cs was not found", "Foo.cs was not found")]
    [TestCase("'/' expected", "'/' expected")]
    public void Sanitize_String_ReturnsExpectedCause(string? input, string expected)
    {
        Assert.That(WorkspaceReloadCause.Sanitize(input), Is.EqualTo(expected));
    }

    [Test]
    public void Sanitize_String_TruncatesTo200CharactersWithEllipsis()
    {
        var result = WorkspaceReloadCause.Sanitize(new string('x', 300));

        Assert.That(result, Is.EqualTo(new string('x', 200) + "..."));
    }

    [Test]
    public void Sanitize_Exception_PrefixesTypeNameAndStripsUnixPath()
    {
        var ex = new ArgumentException("bad input /home/u/src/Foo.sln");

        Assert.That(WorkspaceReloadCause.Sanitize(ex), Is.EqualTo("ArgumentException: bad input Foo.sln"));
    }

    [Test]
    public void Sanitize_Exception_StripsWindowsPathDirectories()
    {
        var ex = new InvalidOperationException(@"failed reading C:\Users\x\proj\Foo.csproj");

        Assert.That(WorkspaceReloadCause.Sanitize(ex), Is.EqualTo("InvalidOperationException: failed reading Foo.csproj"));
    }

    [Test]
    public void Sanitize_Exception_EmptyMessage_ReturnsTypeNameOnly()
    {
        var ex = new InvalidOperationException(string.Empty);

        Assert.That(WorkspaceReloadCause.Sanitize(ex), Is.EqualTo("InvalidOperationException"));
    }

    [Test]
    public void ReloadFailure_IsNullForNewManager()
    {
        Assert.That(Manager.LoadTracking.ReloadFailure, Is.Null);
    }

    [Test]
    public void RecordReloadFailure_StoresSanitizedRecord()
    {
        var before = DateTime.UtcNow;
        Manager.LoadTrackerForTest.RecordReloadFailure(
            WorkspaceReloadTriggerKind.ProjectFileChange,
            @"C:\repo\src\Foo.csproj",
            new InvalidOperationException(@"failed at C:\repo\src\Bar.props"),
            true);
        var after = DateTime.UtcNow;

        var record = Manager.LoadTracking.ReloadFailure;
        Assert.That(record, Is.Not.Null);
        Assert.That(record!.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.ProjectFileChange));
        Assert.That(record.TriggerFile, Is.EqualTo("Foo.csproj"));
        Assert.That(record.Attempts, Is.EqualTo(1));
        Assert.That(record.OldWorkspaceKept, Is.True);
        Assert.That(record.Cause, Is.EqualTo("InvalidOperationException: failed at Bar.props"));
        Assert.That(record.FailedAtUtc.Kind, Is.EqualTo(DateTimeKind.Utc));
        Assert.That(record.FailedAtUtc, Is.GreaterThanOrEqualTo(before).And.LessThanOrEqualTo(after));
    }

    [Test]
    public void RecordReloadFailure_SecondCall_IncrementsAttempts()
    {
        Manager.LoadTrackerForTest.RecordReloadFailure(WorkspaceReloadTriggerKind.ExplicitLoad, null, new InvalidOperationException("first"), false);
        Manager.LoadTrackerForTest.RecordReloadFailure(WorkspaceReloadTriggerKind.WatcherError, null, new InvalidOperationException("second"), false);

        Assert.That(Manager.LoadTracking.ReloadFailure?.Attempts, Is.EqualTo(2));
        Assert.That(Manager.LoadTracking.ReloadFailure?.Cause, Is.EqualTo("InvalidOperationException: second"));
    }

    [Test]
    public void ClearReloadFailure_ResetsToNull()
    {
        Manager.LoadTrackerForTest.RecordReloadFailure(WorkspaceReloadTriggerKind.ExplicitLoad, null, new InvalidOperationException("x"), true);

        Manager.LoadTrackerForTest.ClearReloadFailure();

        Assert.That(Manager.LoadTracking.ReloadFailure, Is.Null);
    }

    [Test]
    public void RecordReloadFailure_AfterClear_StartsAttemptsAtOne()
    {
        Manager.LoadTrackerForTest.RecordReloadFailure(WorkspaceReloadTriggerKind.ExplicitLoad, null, new InvalidOperationException("x"), true);
        Manager.LoadTrackerForTest.RecordReloadFailure(WorkspaceReloadTriggerKind.ExplicitLoad, null, new InvalidOperationException("y"), true);
        Manager.LoadTrackerForTest.ClearReloadFailure();

        Manager.LoadTrackerForTest.RecordReloadFailure(WorkspaceReloadTriggerKind.StartupLoad, null, new InvalidOperationException("z"), false);

        Assert.That(Manager.LoadTracking.ReloadFailure?.Attempts, Is.EqualTo(1));
        Assert.That(Manager.LoadTracking.ReloadFailure?.Trigger, Is.EqualTo(WorkspaceReloadTriggerKind.StartupLoad));
    }
}
