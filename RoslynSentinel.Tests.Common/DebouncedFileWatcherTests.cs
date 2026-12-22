using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NUnit.Framework;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Engines.Core.Workspace;

namespace RoslynSentinel.Tests.Common;

// DebouncedFileWatcher contract: the accept predicate gates arming, the debounce is trailing-edge on the injected
// TimeProvider, rename old paths are emitted as RenamedFrom, faults latch and take atomically, a non-overflow error
// re-creates the root's watcher, and events after Dispose are ignored. Timer tests use FakeTimeProvider (no sleeps);
// only RealWatcher_TempDir_DeliversCsChange touches a real FileSystemWatcher, on a directory under the scratch root.
[TestFixture]
public class DebouncedFileWatcherTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Debounce = WatcherPathFilters.CreateDefaultOptions().Debounce;
    private static readonly TimeSpan Early = TimeSpan.FromMilliseconds(300);
    private static readonly string SyntheticRoot = Path.Combine(Path.GetTempPath(), "dfw-synthetic");

    private readonly List<DebouncedFileWatcher> _watchers = new();
    private readonly List<string> _tempDirs = new();

    [TearDown]
    public void TearDown()
    {
        foreach (var watcher in _watchers)
        {
            watcher.Dispose();
        }

        _watchers.Clear();

        foreach (var dir in _tempDirs)
        {
            // Best effort: a watcher still holding the directory is released by Dispose above.
            try
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, recursive: true);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        _tempDirs.Clear();
    }

    [Test]
    public void AddRoot_TwoRoots_ClearRootsRemovesBoth()
    {
        var watcher = Create(_ => true, Done);
        var first = NewTempDir();
        var second = NewTempDir();

        watcher.AddRoot(first);
        watcher.AddRoot(second);
        Assert.That(watcher.WatchedRoots, Is.EquivalentTo(new[] { first, second }));

        watcher.ClearRoots();
        Assert.That(watcher.WatchedRoots, Is.Empty);
    }

    [Test]
    public void AcceptedEvents_WithinDebounce_FireElapsedOnce()
    {
        var clock = new FakeTimeProvider(Start);
        var elapsed = 0;
        var watcher = Create(_ => true, () => { elapsed++; return Task.CompletedTask; }, clock);

        watcher.RaiseEventForTest(Event(WatcherChangeTypes.Changed, "App", "A.cs"));
        watcher.RaiseEventForTest(Event(WatcherChangeTypes.Changed, "App", "B.cs"));
        watcher.RaiseEventForTest(Event(WatcherChangeTypes.Changed, "App", "C.cs"));
        Assert.That(elapsed, Is.EqualTo(0));

        clock.Advance(Debounce);
        Assert.That(elapsed, Is.EqualTo(1));
    }

    [Test]
    public void LateEvent_PushesDeadline_TrailingEdge()
    {
        var clock = new FakeTimeProvider(Start);
        var elapsed = 0;
        var watcher = Create(_ => true, () => { elapsed++; return Task.CompletedTask; }, clock);

        watcher.RaiseEventForTest(Event(WatcherChangeTypes.Changed, "App", "A.cs"));
        clock.Advance(Early);
        watcher.RaiseEventForTest(Event(WatcherChangeTypes.Changed, "App", "B.cs"));

        // The first deadline (Start + Debounce) has passed in spirit, but the late event moved it to Start + Early + Debounce.
        clock.Advance(Debounce - Early);
        Assert.That(elapsed, Is.EqualTo(0));

        clock.Advance(Early);
        Assert.That(elapsed, Is.EqualTo(1));
    }

    [Test]
    public void RejectedEvent_DoesNotArm()
    {
        var clock = new FakeTimeProvider(Start);
        var elapsed = 0;
        var watcher = Create(_ => false, () => { elapsed++; return Task.CompletedTask; }, clock);

        watcher.RaiseEventForTest(Event(WatcherChangeTypes.Changed, "App", "A.cs"));
        clock.Advance(Debounce + Debounce);

        Assert.That(elapsed, Is.EqualTo(0));
    }

    [Test]
    public void UnwatchedExtensionOrIgnoredDir_NeverReachesAccept()
    {
        var accepts = 0;
        var watcher = Create(_ => { accepts++; return true; }, Done);

        watcher.RaiseEventForTest(Event(WatcherChangeTypes.Changed, "App", "notes.txt"));
        watcher.RaiseEventForTest(Event(WatcherChangeTypes.Changed, "App", "bin", "Program.cs"));
        watcher.RaiseEventForTest(Event(WatcherChangeTypes.Created, "App", "obj", "X.cs"));
        watcher.RaiseEventForTest(Event(WatcherChangeTypes.Changed, "App", "OBJ", "Y.cs"));

        Assert.That(accepts, Is.EqualTo(0));
    }

    [Test]
    public void Rename_EmitsRenamedFromThenRenamed()
    {
        var events = new List<WatchedFileEvent>();
        var watcher = Create(e => { events.Add(e); return true; }, Done);
        var dir = Synthetic("App");

        // Old name watched, new name watched: the old path first, then the new one.
        watcher.RaiseEventForTest(new RenamedEventArgs(WatcherChangeTypes.Renamed, dir, "Foo.cs", "Old.cs"));
        Assert.That(events, Is.EqualTo(new[]
        {
            new WatchedFileEvent(Path.Combine(dir, "Old.cs"), WatchedFileEventKind.RenamedFrom),
            new WatchedFileEvent(Path.Combine(dir, "Foo.cs"), WatchedFileEventKind.Renamed),
        }));

        // Foo.cs -> Foo.txt: the new name is not watched, so only the old path is emitted.
        events.Clear();
        watcher.RaiseEventForTest(new RenamedEventArgs(WatcherChangeTypes.Renamed, dir, "Foo.txt", "Foo.cs"));
        Assert.That(events, Is.EqualTo(new[]
        {
            new WatchedFileEvent(Path.Combine(dir, "Foo.cs"), WatchedFileEventKind.RenamedFrom),
        }));
    }

    [Test]
    public void Error_LatchesFaults_TakeClears_RestoreOrs()
    {
        var watcher = Create(_ => true, Done);

        watcher.RaiseErrorForTest(new IOException("probe"));
        Assert.That(watcher.HasPendingOverflow, Is.True);
        Assert.That(watcher.TakeFaults(), Is.EqualTo(new WatcherFaults(true, true)));
        Assert.That(watcher.TakeFaults(), Is.EqualTo(new WatcherFaults(false, false)));
        Assert.That(watcher.HasPendingOverflow, Is.False);

        watcher.RestoreFaults(new WatcherFaults(true, false));
        Assert.That(watcher.HasPendingOverflow, Is.True);
        watcher.RestoreFaults(new WatcherFaults(false, true));
        Assert.That(watcher.TakeFaults(), Is.EqualTo(new WatcherFaults(true, true)));
        Assert.That(watcher.TakeFaults(), Is.EqualTo(new WatcherFaults(false, false)));
    }

    [Test]
    public void Error_NonOverflow_RecreatesWatcherForRoot()
    {
        var root = NewTempDir();
        var watcher = Create(_ => true, Done);
        watcher.AddRoot(root);

        watcher.RaiseErrorForTest(new IOException("probe"), root);
        Assert.That(watcher.WatcherRestarts, Is.EqualTo(1));
        Assert.That(watcher.WatchedRoots, Is.EquivalentTo(new[] { root }));

        // An overflow never restarts a watcher.
        watcher.RaiseErrorForTest(new InternalBufferOverflowException("probe"), root);
        Assert.That(watcher.WatcherRestarts, Is.EqualTo(1));

        // A root that was cleared has no watcher left to restart.
        watcher.ClearRoots();
        watcher.RaiseErrorForTest(new IOException("probe"), root);
        Assert.That(watcher.WatcherRestarts, Is.EqualTo(1));

        Assert.That(watcher.TakeFaults(), Is.EqualTo(new WatcherFaults(true, true)));
    }

    [Test]
    public void AfterDispose_EventsAndArmAreIgnored()
    {
        var clock = new FakeTimeProvider(Start);
        var accepts = 0;
        var elapsed = 0;
        var watcher = Create(_ => { accepts++; return true; }, () => { elapsed++; return Task.CompletedTask; }, clock);

        watcher.Dispose();

        Assert.That(() => watcher.RaiseEventForTest(Event(WatcherChangeTypes.Changed, "App", "A.cs")), Throws.Nothing);
        Assert.That(() => watcher.Arm(), Throws.Nothing);
        clock.Advance(Debounce + Debounce);

        Assert.That(accepts, Is.EqualTo(0));
        Assert.That(elapsed, Is.EqualTo(0));
    }

    // Non-parallel: a real FileSystemWatcher on disk, timing-sensitive under load (5 s tolerance).
    [Test]
    [NonParallelizable]
    public async Task RealWatcher_TempDir_DeliversCsChange()
    {
        var root = NewTempDir();
        var file = Path.Combine(root, "Probe.cs");
        var delivered = new TaskCompletionSource<WatchedFileEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var watcher = Create(
            e =>
            {
                if (string.Equals(e.FullPath, file, StringComparison.OrdinalIgnoreCase))
                {
                    delivered.TrySetResult(e);
                }

                return true;
            },
            Done,
            TimeProvider.System);

        watcher.AddRoot(root);
        await File.WriteAllTextAsync(file, "class Probe { }");

        var finished = await Task.WhenAny(delivered.Task, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.That(finished, Is.SameAs(delivered.Task), "no accept call for the .cs write within 5 s");
        Assert.That(delivered.Task.Result.FullPath, Is.EqualTo(file));
    }

    private static Task Done() => Task.CompletedTask;

    private DebouncedFileWatcher Create(
        Func<WatchedFileEvent, bool> accept,
        Func<Task> elapsed,
        TimeProvider? clock = null)
    {
        var watcher = new DebouncedFileWatcher(
            WatcherPathFilters.CreateDefaultOptions(),
            accept,
            elapsed,
            NullLogger.Instance,
            clock ?? new FakeTimeProvider(Start));
        _watchers.Add(watcher);
        return watcher;
    }

    private string NewTempDir()
    {
        var dir = Path.Combine(ScratchRoot.Resolve(), "tmp", "DebouncedFileWatcherTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _tempDirs.Add(dir);
        return dir;
    }

    private static string Synthetic(params string[] parts)
        => Path.Combine(new[] { SyntheticRoot }.Concat(parts).ToArray());

    private static FileSystemEventArgs Event(WatcherChangeTypes type, params string[] parts)
    {
        var full = Synthetic(parts);
        return new FileSystemEventArgs(type, Path.GetDirectoryName(full)!, Path.GetFileName(full));
    }
}
