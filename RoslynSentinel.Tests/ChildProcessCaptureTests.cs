using System.Diagnostics;

using RoslynSentinel.Common.ChildProcess;

namespace RoslynSentinel.Tests;

// ChildProcessCapture reads the pipes on dedicated threads, so a busy thread pool cannot truncate output
// (history: docs/current/issues/closed/issue_process_spawn_test_flake.md).
[TestFixture]
[Category("OutOfProcess")] // starts cmd/ping processes; excluded from RunTest suite "fast" (the default), run with suite "full"
[NonParallelizable] // writes Environment.SetEnvironmentVariable
public class ChildProcessCaptureTests
{
    private static Process StartCmd(string arguments)
    {
        var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = arguments,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            },
        };
        process.Start();
        process.StandardInput.Close();
        return process;
    }

    private static HashSet<int> PingIds()
    {
        var ids = new HashSet<int>();
        foreach (var p in Process.GetProcessesByName("ping"))
        {
            ids.Add(p.Id);
            p.Dispose();
        }

        return ids;
    }

    /// <summary>Kills only the pings this test started (ids that did not exist before it), never other sessions' pings.</summary>
    private static void KillPingsStartedSince(HashSet<int> before)
    {
        foreach (var p in Process.GetProcessesByName("ping"))
        {
            try
            {
                if (!before.Contains(p.Id))
                {
                    p.Kill();
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // Already gone.
            }
            finally
            {
                p.Dispose();
            }
        }
    }

    [SetUp]
    public void RequireWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Ignore("These fakes use cmd.exe and ping.exe.");
        }
    }

    [Test]
    public async Task RunAsync_RootExitsWhileGrandchildHoldsPipe_ReturnsAfterDrainGraceWithExitCode()
    {
        var before = PingIds();
        try
        {
            // cmd exits at once; the backgrounded ping inherits stdout/stderr and holds them for ~19 s.
            using var process = StartCmd("/c start /b ping -n 20 127.0.0.1");
            var sw = Stopwatch.StartNew();

            var result = await ChildProcessCapture.RunAsync(process, TimeSpan.FromSeconds(60), CancellationToken.None);

            sw.Stop();
            Assert.That(result.TimedOut, Is.False);
            Assert.That(result.RootExited, Is.True);
            Assert.That(result.ExitCode, Is.EqualTo(0));
            Assert.That(result.DrainTimedOut, Is.True);
            Assert.That(sw.Elapsed, Is.LessThan(ChildProcessCapture.DefaultDrainGrace + TimeSpan.FromSeconds(8)),
                "the helper must wait for process exit plus the drain grace, not for the grandchild's pipe EOF");
        }
        finally
        {
            KillPingsStartedSince(before);
        }
    }

    [Test]
    public async Task RunAsync_QuickChild_ReturnsTextAndExitCodeWithoutDrainTimeout()
    {
        using var process = StartCmd("/c echo hello-out& echo hello-err 1>&2& exit /b 3");

        var result = await ChildProcessCapture.RunAsync(process, TimeSpan.FromSeconds(60), CancellationToken.None);

        Assert.That(result.TimedOut, Is.False);
        Assert.That(result.RootExited, Is.True);
        Assert.That(result.ExitCode, Is.EqualTo(3));
        Assert.That(result.DrainTimedOut, Is.False);
        Assert.That(result.StdOut, Does.Contain("hello-out"));
        Assert.That(result.StdErr, Does.Contain("hello-err"));
    }

    // Can fail only under full-run load (seen once in a full run; passes alone): it occupies the thread pool and waits on
    // a real child process with a time limit.
    [Test]
    public async Task RunAsync_ThreadPoolOccupied_StillDrainsEveryLine()
    {
        const int lineCount = 2000; // far more than the 4 KB pipe buffer: cmd cannot exit unless the pipe is drained
        const int blockerCount = 1000; // more than the pool can inject threads for while this test waits

        // Deliberately not disposed: blockers still queued when the test ends call Wait on it later.
        var release = new ManualResetEventSlim();
        Task<ChildProcessCaptureResult> capture;
        bool exitedWhilePoolOccupied;
        using var process = StartCmd($"/c for /L %i in (1,1,{lineCount}) do @echo line-%i");
        try
        {
            for (var i = 0; i < blockerCount; i++)
            {
                ThreadPool.UnsafeQueueUserWorkItem(static state => ((ManualResetEventSlim)state!).Wait(), release);
            }

            capture = ChildProcessCapture.RunAsync(process, TimeSpan.FromSeconds(60), CancellationToken.None);

            // Synchronous on purpose: an await here would need the very pool this test occupies.
#pragma warning disable AsyncFixer02
            exitedWhilePoolOccupied = process.WaitForExit(TimeSpan.FromSeconds(8));
#pragma warning restore AsyncFixer02
        }
        finally
        {
            release.Set();
        }

        var result = await capture;

        Assert.That(exitedWhilePoolOccupied, Is.True, "the pipe must be drained without a free pool thread");
        Assert.That(result.DrainTimedOut, Is.False);
        Assert.That(
            result.StdOut.Split("\r\n", StringSplitOptions.RemoveEmptyEntries),
            Is.EqualTo(Enumerable.Range(1, lineCount).Select(i => $"line-{i}")));
    }

    [Test]
    public async Task RunAsync_ChildOutlivesTimeout_KillsTreeAndReportsRootNotExited()
    {
        var before = PingIds();
        try
        {
            using var process = StartCmd("/c ping -n 30 127.0.0.1");

            var result = await ChildProcessCapture.RunAsync(process, TimeSpan.FromSeconds(2), CancellationToken.None);

            Assert.That(result.TimedOut, Is.True);
            Assert.That(result.RootExited, Is.False);
            Assert.That(result.ExitCode, Is.Null);
        }
        finally
        {
            // The tree kill should already have reaped ping; this only backstops a failed kill.
            KillPingsStartedSince(before);
        }
    }

    [Test]
    public async Task RunAsync_CallerCancellation_KillsTreeAndThrows()
    {
        var before = PingIds();
        try
        {
            using var process = StartCmd("/c ping -n 30 127.0.0.1");
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

            await Assert.ThatAsync(
                async () => await ChildProcessCapture.RunAsync(process, TimeSpan.FromSeconds(60), cts.Token),
                Throws.InstanceOf<OperationCanceledException>());
        }
        finally
        {
            KillPingsStartedSince(before);
        }
    }

    private static ChildProcessRequest CmdRequest(TimeSpan timeout, params string[] arguments)
    {
        return new ChildProcessRequest("cmd.exe", arguments, timeout);
    }

    /// <summary>Polls until no ping started since <paramref name="before"/> is alive; false when the limit passes first.</summary>
    private static async Task<bool> WaitForNoNewPingsAsync(HashSet<int> before, TimeSpan limit)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            var running = PingIds();
            running.ExceptWith(before);
            if (running.Count == 0)
            {
                return true;
            }

            if (sw.Elapsed > limit)
            {
                return false;
            }

            await Task.Delay(100);
        }
    }

    [Test]
    public async Task RunAsync_Request_HeldPipeNeverWrites_TimesOutPromptly()
    {
        var before = PingIds();
        try
        {
            // cmd and its ping child both stay alive holding stdout/stderr and write nothing (ping output goes to nul).
            var request = CmdRequest(TimeSpan.FromSeconds(1.5), "/c", "ping", "-n", "30", "127.0.0.1", ">nul");
            var sw = Stopwatch.StartNew();

            var result = await ChildProcessCapture.RunAsync(request, CancellationToken.None);

            sw.Stop();
            Assert.That(result.TimedOut, Is.True);
            Assert.That(result.RootExited, Is.False);
            Assert.That(result.ExitCode, Is.Null);
            Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(10)),
                "the timeout must fire even though nothing was ever written or closed on the pipe");
        }
        finally
        {
            KillPingsStartedSince(before);
        }
    }

    [Test]
    public async Task RunAsync_Request_RootExitsWhileGrandchildHoldsPipe_ReturnsAfterDrainGraceWithExitCode()
    {
        var before = PingIds();
        try
        {
            var request = CmdRequest(TimeSpan.FromSeconds(60), "/c", "start", "/b", "ping", "-n", "20", "127.0.0.1")
                with
            {
                DrainGrace = TimeSpan.FromSeconds(1)
            };
            var sw = Stopwatch.StartNew();

            var result = await ChildProcessCapture.RunAsync(request, CancellationToken.None);

            sw.Stop();
            Assert.That(result.TimedOut, Is.False);
            Assert.That(result.RootExited, Is.True);
            Assert.That(result.ExitCode, Is.EqualTo(0));
            Assert.That(result.DrainTimedOut, Is.True);
            Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(9)),
                "the helper must wait for process exit plus the 1 s drain grace, not for the grandchild's pipe EOF");
        }
        finally
        {
            KillPingsStartedSince(before);
        }
    }

    [Test]
    public async Task RunAsync_Request_NoStdInPayload_ChildSeesEofAndReturnsPromptly()
    {
        // findstr "^" echoes stdin; with stdin closed it finds nothing and exits (code 1) at once.
        var request = new ChildProcessRequest("findstr.exe", ["^"], TimeSpan.FromSeconds(10));
        var sw = Stopwatch.StartNew();

        var result = await ChildProcessCapture.RunAsync(request, CancellationToken.None);

        sw.Stop();
        Assert.That(result.TimedOut, Is.False);
        Assert.That(result.StdOut, Is.Empty);
        Assert.That(sw.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)), "a child reading stdin must see EOF, not block on an inherited handle");
    }

    [Test]
    public async Task RunAsync_Request_StdInPayload_ChildEchoesItAndStdInIsClosed()
    {
        var request = new ChildProcessRequest("findstr.exe", ["^"], TimeSpan.FromSeconds(10))
        {
            StdInBytes = System.Text.Encoding.ASCII.GetBytes("alpha\r\nbeta\r\n"),
        };

        var result = await ChildProcessCapture.RunAsync(request, CancellationToken.None);

        Assert.That(result.TimedOut, Is.False);
        Assert.That(result.ExitCode, Is.EqualTo(0));
        Assert.That(result.StdOut, Does.Contain("alpha"));
        Assert.That(result.StdOut, Does.Contain("beta"));
    }

    [Test]
    public async Task RunAsync_Request_CaptureStdOutBytes_ReturnsNonUtf8BytesUnchanged()
    {
        // Not a leading FF FE: cmd's type treats that as a UTF-16 BOM and drops it.
        byte[] expected = [0x41, 0xFF, 0xFE, 0x80, 0x42];
        var path = Path.Combine(Path.GetTempPath(), $"childprocesscapture-{Guid.NewGuid():N}.bin");
        await File.WriteAllBytesAsync(path, expected);
        try
        {
            var request = CmdRequest(TimeSpan.FromSeconds(10), "/c", "type", path) with { CaptureStdOutBytes = true };

            var result = await ChildProcessCapture.RunAsync(request, CancellationToken.None);

            Assert.That(result.TimedOut, Is.False);
            Assert.That(result.StdOutBytes, Is.EqualTo(expected));
            Assert.That(result.StdOut, Is.EqualTo(System.Text.Encoding.UTF8.GetString(expected)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task RunAsync_Request_TextMode_LeavesStdOutBytesNull()
    {
        var request = CmdRequest(TimeSpan.FromSeconds(10), "/c", "echo", "hi");

        var result = await ChildProcessCapture.RunAsync(request, CancellationToken.None);

        Assert.That(result.StdOutBytes, Is.Null);
        Assert.That(result.StdOut, Does.Contain("hi"));
    }

    [Test]
    [NonParallelizable] // writes Environment.SetEnvironmentVariable
    public async Task RunAsync_Request_Environment_SetsAndRemovesVariables()
    {
        Environment.SetEnvironmentVariable("RS_CPC_REMOVE", "present");
        try
        {
            var request = CmdRequest(TimeSpan.FromSeconds(10), "/c", "echo", "A=%RS_CPC_SET%", "B=%RS_CPC_REMOVE%")
                with
            {
                Environment = new Dictionary<string, string?>
                {
                    ["RS_CPC_SET"] = "value1",
                    ["RS_CPC_REMOVE"] = null,
                },
            };

            var result = await ChildProcessCapture.RunAsync(request, CancellationToken.None);

            Assert.That(result.StdOut, Does.Contain("A=value1"));
            // cmd leaves an undefined variable reference as literal text.
            Assert.That(result.StdOut, Does.Contain("B=%RS_CPC_REMOVE%"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("RS_CPC_REMOVE", null);
        }
    }

    [Test]
    public async Task RunAsync_Request_CallerCancellation_KillsChildAndThrows()
    {
        var before = PingIds();
        try
        {
            var request = CmdRequest(TimeSpan.FromSeconds(60), "/c", "ping", "-n", "30", "127.0.0.1", ">nul");
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

            await Assert.ThatAsync(
                async () => await ChildProcessCapture.RunAsync(request, cts.Token),
                Throws.InstanceOf<OperationCanceledException>());

            Assert.That(await WaitForNoNewPingsAsync(before, TimeSpan.FromSeconds(3)), Is.True,
                "cancellation must kill the whole process tree, including the ping child");
        }
        finally
        {
            KillPingsStartedSince(before);
        }
    }

    [Test]
    public async Task ChildProcessRequest_NoTimeout_IsBoundedByDefaultTimeout()
    {
        var request = new ChildProcessRequest("cmd.exe", ["/c", "echo", "x"]);

        Assert.That(request.Timeout, Is.Null);
        Assert.That(request.EffectiveTimeout, Is.EqualTo(ChildProcessRequest.DefaultTimeout));
        Assert.That(ChildProcessRequest.DefaultTimeout, Is.EqualTo(TimeSpan.FromSeconds(30)));
        Assert.That(
            () => new ChildProcessRequest("cmd.exe", ["/c", "echo", "x"], TimeSpan.Zero),
            Throws.InstanceOf<ArgumentOutOfRangeException>());

        // A `with` copy bypasses the constructor check, so RunAsync validates again before starting anything.
        await Assert.ThatAsync(
            async () => await ChildProcessCapture.RunAsync(request with { Timeout = TimeSpan.Zero }, CancellationToken.None),
            Throws.InstanceOf<ArgumentOutOfRangeException>());
    }

    [Test]
    public void ThrowIfTimedOut_TimedOutResult_ThrowsTimeoutExceptionNamingCommandAndStderrTail()
    {
        var stderr = new string('x', 600) + "TAILMARK";
        var result = new ChildProcessCaptureResult("out", stderr, TimedOut: true, RootExited: false, ExitCode: null, DrainTimedOut: false);

        var ex = Assert.Throws<TimeoutException>(() => result.ThrowIfTimedOut("dotnet build Foo.sln"));

        Assert.That(ex!.Message, Does.Contain("dotnet build Foo.sln"));
        Assert.That(ex.Message, Does.Contain("killed after timing out"));
        Assert.That(ex.Message, Does.Contain("TAILMARK"));
        Assert.That(ex.Message, Does.Not.Contain(new string('x', 501)), "only the last ~500 characters of stderr are included");
    }

    [Test]
    public void ThrowIfTimedOut_TimedOutResultWithoutStderr_MessageHasNoStderrSuffix()
    {
        var result = new ChildProcessCaptureResult("out", string.Empty, TimedOut: true, RootExited: false, ExitCode: null, DrainTimedOut: false);

        var ex = Assert.Throws<TimeoutException>(() => result.ThrowIfTimedOut("tool"));

        Assert.That(ex!.Message, Does.Not.Contain("stderr"));
    }

    [Test]
    public void ThrowIfTimedOut_NormalResult_ReturnsSameResult()
    {
        var result = new ChildProcessCaptureResult("out", "err", TimedOut: false, RootExited: true, ExitCode: 0, DrainTimedOut: false);

        Assert.That(result.ThrowIfTimedOut("tool"), Is.SameAs(result));
    }

    [Test]
    public void Describe_JoinsFileNameAndArgumentsQuotingWhitespace()
    {
        var request = new ChildProcessRequest("git", ["commit", "-m", "two words", "plain"]);

        Assert.That(request.Describe(), Is.EqualTo("git commit -m \"two words\" plain"));
    }
}
