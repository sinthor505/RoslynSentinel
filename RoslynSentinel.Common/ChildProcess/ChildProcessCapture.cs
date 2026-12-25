using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace RoslynSentinel.Common.ChildProcess;

/// <summary>
/// What <see cref="ChildProcessCapture.RunAsync(Process, TimeSpan, CancellationToken, TimeSpan?)"/> observed. ExitCode is null when the root process never exited on its own (timeout kill).
/// StdOutBytes is the raw stdout, set only when the request asked for CaptureStdOutBytes (StdOut is then its UTF-8 decoding); otherwise null.
/// </summary>
public sealed record ChildProcessCaptureResult(
    string StdOut,
    string StdErr,
    bool TimedOut,
    bool RootExited,
    int? ExitCode,
    bool DrainTimedOut,
    byte[]? StdOutBytes = null)
{
    private const int StdErrTailLength = 500;

    /// <summary>
    /// No-op when the run did not time out; otherwise throws <see cref="TimeoutException"/> naming <paramref name="commandDescription"/>,
    /// saying the process tree was killed after timing out and appending the last ~500 characters of StdErr when there are any.
    /// Returns this result so calls chain: <c>(await RunAsync(request, ct)).ThrowIfTimedOut(request.Describe())</c>.
    /// </summary>
    public ChildProcessCaptureResult ThrowIfTimedOut(string commandDescription)
    {
        if (!TimedOut)
        {
            return this;
        }

        var message = $"'{commandDescription}' was killed after timing out.";
        if (StdErr.Length > 0)
        {
            var tail = StdErr.Length > StdErrTailLength ? StdErr[^StdErrTailLength..] : StdErr;
            message += $" Last stderr: {tail.Trim()}";
        }

        throw new TimeoutException(message);
    }
}

/// <summary>
/// Captures stdout/stderr of a started child process and waits for the PROCESS to exit, not for pipe EOF. A grandchild
/// that inherited the redirected pipes (an MSBuild worker node with /nodeReuse:true) keeps the pipes open after the root
/// exited, so an EOF-based wait (ReadToEndAsync, Process.WaitForExitAsync with BeginOutputReadLine) lasts until the
/// timeout. Here the reads are chunked loops into locked sinks, so partial text can be taken while a read is still pending.
/// </summary>
/// <remarks>
/// The reads are synchronous on dedicated LongRunning threads, as in <c>GitProcess</c> (RoslynSentinel.Git): async reads of
/// a redirected pipe run on pool threads, so a saturated pool could stall them past the drain grace and truncate the output.
/// Differs from <c>GitProcess</c>, which returns no output on a held pipe: this helper gives the reads a drain grace after
/// exit, then stops waiting, keeps what was read and reports DrainTimedOut so the caller can continue with the real exit
/// code and possibly incomplete output. A synchronous read cannot be cancelled, so an abandoned reader thread lives until
/// the pipe closes.
/// </remarks>
// TODO: interim in Common (tool-surface names, child process): Engines.Core SolutionRestore, Engines.BuildTest (BuildEngine, TestRunEngine), Engines.Basic ProjectSetupEngine, SubAgent.Harness SubAgentChildServerLauncher and Utilities.PlanStepRunner DotnetProcess run child processes through it
public static class ChildProcessCapture
{
    /// <summary>How long the reads get to reach EOF after the process exited (or was killed) before they are abandoned.</summary>
    public static readonly TimeSpan DefaultDrainGrace = TimeSpan.FromSeconds(4);

    /// <summary>
    /// <paramref name="process"/> must already be started with RedirectStandardOutput and RedirectStandardError.
    /// Caller cancellation kills the process tree and rethrows <see cref="OperationCanceledException"/>. A timeout kills
    /// the tree and returns TimedOut with RootExited reporting whether the root had exited before the kill.
    /// </summary>
    public static Task<ChildProcessCaptureResult> RunAsync(
        Process process,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        TimeSpan? drainGrace = null)
    {
        return RunCoreAsync(process, timeout, cancellationToken, drainGrace ?? DefaultDrainGrace, captureStdOutBytes: false);
    }

    /// <summary>
    /// Starts the child described by <paramref name="request"/> (no console window, no shell, stdin/stdout/stderr redirected,
    /// text decoded as UTF-8), then captures it exactly like <see cref="RunAsync(Process, TimeSpan, CancellationToken, TimeSpan?)"/>:
    /// the timeout is armed before any read and fires even when the child or a grandchild holds the pipes open without writing,
    /// stdout and stderr are pumped concurrently, and the wait is for process exit, not pipe EOF. A timeout kills the process tree
    /// and is reported as TimedOut (use <see cref="ChildProcessCaptureResult.ThrowIfTimedOut"/> to turn it into an exception).
    /// The stdin payload is written on its own task and stdin is always closed, so a child that exits early (broken pipe) does not
    /// delay the wait. Caller cancellation kills the process tree and rethrows <see cref="OperationCanceledException"/>.
    /// </summary>
    /// <exception cref="System.ComponentModel.Win32Exception">The executable could not be started (not found, access denied); propagated as-is, callers are tests and engines.</exception>
    /// <exception cref="InvalidOperationException">The process could not be started for a non-OS reason; propagated as-is.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The request's explicit Timeout is not greater than zero (possible through a <c>with</c> copy).</exception>
    public static async Task<ChildProcessCaptureResult> RunAsync(ChildProcessRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(request.EffectiveTimeout, TimeSpan.Zero);

        // Disposed on every path (start failure, cancellation, normal return).
        using var process = new Process { StartInfo = CreateStartInfo(request) };
        process.Start();
#pragma warning disable AsyncFixer04
        // Fire and forget on purpose: FeedStdInAsync swallows pipe/dispose failures and always closes stdin, so it cannot fault unobserved or delay the wait.
        _ = FeedStdInAsync(process, request.StdInBytes);
#pragma warning restore AsyncFixer04

        return await RunCoreAsync(
            process, request.EffectiveTimeout, cancellationToken, request.DrainGrace ?? DefaultDrainGrace, request.CaptureStdOutBytes)
            .ConfigureAwait(false);
    }

    private static async Task<ChildProcessCaptureResult> RunCoreAsync(
        Process process,
        TimeSpan timeout,
        CancellationToken cancellationToken,
        TimeSpan grace,
        bool captureStdOutBytes)
    {
        // The timeout is armed before the reads start, so no read can precede it.
        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        var stdoutBytes = captureStdOutBytes ? new MemoryStream() : null;
        // The streams are taken here, on the caller's thread; the pumps only read them.
        var stdoutReader = process.StandardOutput;
        var stderrReader = process.StandardError;
        var stdoutPump = StartOnDedicatedThread(stdoutBytes is null
            ? () => PumpText(stdoutReader, stdout)
            : () => PumpBytes(stdoutReader.BaseStream, stdoutBytes));
        var reads = Task.WhenAll(stdoutPump, StartOnDedicatedThread(() => PumpText(stderrReader, stderr)));

        try
        {
            await process.WaitForExitAsync(linkedCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            TryKillTree(process);
            throw;
        }
        catch (OperationCanceledException)
        {
            var rootExited = HasExited(process);
            TryKillTree(process);
            var drainTimedOutAfterKill = await DrainAsync(reads, grace).ConfigureAwait(false);
            return BuildResult(
                stdout, stderr, stdoutBytes, timedOut: true, rootExited: rootExited,
                exitCode: rootExited ? process.ExitCode : null, drainTimedOut: drainTimedOutAfterKill);
        }

        var drainTimedOut = await DrainAsync(reads, grace).ConfigureAwait(false);
        return BuildResult(
            stdout, stderr, stdoutBytes, timedOut: false, rootExited: true,
            exitCode: process.ExitCode, drainTimedOut: drainTimedOut);
    }

    private static ProcessStartInfo CreateStartInfo(ChildProcessRequest request)
    {
        // UTF-8 without BOM for text mode; in byte mode the stdout encoding is unused (the raw stream is read).
        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        var startInfo = new ProcessStartInfo
        {
            FileName = request.FileName,
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = utf8,
            StandardErrorEncoding = utf8,
        };

        if (request.WorkingDirectory is not null)
        {
            startInfo.WorkingDirectory = request.WorkingDirectory;
        }

        foreach (var argument in request.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (request.Environment is not null)
        {
            foreach (var (name, value) in request.Environment)
            {
                if (value is null)
                {
                    startInfo.Environment.Remove(name);
                }
                else
                {
                    startInfo.Environment[name] = value;
                }
            }
        }

        return startInfo;
    }

    /// <summary>
    /// Writes the payload (if any) on a pool task and always closes stdin. A child that exits early or never reads stdin
    /// breaks the pipe (IOException) or disposes the stream with the process; both end the task quietly, so it can never fault unobserved.
    /// </summary>
    private static Task FeedStdInAsync(Process process, byte[]? payload)
    {
        if (payload is null || payload.Length == 0)
        {
            CloseStdIn(process);
            return Task.CompletedTask;
        }

        return Task.Run(async () =>
        {
            try
            {
                var stream = process.StandardInput.BaseStream;
                await stream.WriteAsync(payload).ConfigureAwait(false);
                await stream.FlushAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
            {
                // The child exited before reading everything, or the process was disposed.
            }
            finally
            {
                CloseStdIn(process);
            }
        });
    }

    private static void CloseStdIn(Process process)
    {
        try
        {
            process.StandardInput.Close();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // Already closed or the child is gone: stdin is closed either way.
        }
    }

    private static ChildProcessCaptureResult BuildResult(
        StringBuilder stdout,
        StringBuilder stderr,
        MemoryStream? stdoutBytes,
        bool timedOut,
        bool rootExited,
        int? exitCode,
        bool drainTimedOut)
    {
        if (stdoutBytes is null)
        {
            return new ChildProcessCaptureResult(
                Snapshot(stdout), Snapshot(stderr), timedOut, rootExited, exitCode, drainTimedOut);
        }

        byte[] bytes;
        lock (stdoutBytes)
        {
            bytes = stdoutBytes.ToArray();
        }

        return new ChildProcessCaptureResult(
            Encoding.UTF8.GetString(bytes), Snapshot(stderr), timedOut, rootExited, exitCode, drainTimedOut, bytes);
    }

    private static void PumpBytes(Stream stream, MemoryStream sink)
    {
        var buffer = new byte[4096];
        try
        {
            while (true)
            {
                var read = stream.Read(buffer, 0, buffer.Length);
                if (read == 0)
                {
                    return;
                }

                lock (sink)
                {
                    sink.Write(buffer, 0, read);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // Same contract as PumpText: keep the partial bytes.
        }
    }

    /// <summary>
    /// Waits up to <paramref name="grace"/> for the reads; on expiry stops waiting (the readers are abandoned, and the
    /// pumps swallow their own pipe/dispose errors, so they cannot fault unobserved). True when the grace expired.
    /// </summary>
    private static async Task<bool> DrainAsync(Task reads, TimeSpan grace)
    {
        using var graceCts = new CancellationTokenSource();
        await Task.WhenAny(reads, Task.Delay(grace, graceCts.Token)).ConfigureAwait(false);
        await graceCts.CancelAsync().ConfigureAwait(false);

        // Asked of the reads, not of WhenAny: on a busy pool this continuation can run after both have completed.
        return !reads.IsCompleted;
    }

    private static void PumpText(StreamReader reader, StringBuilder sink)
    {
        var buffer = new char[4096];
        try
        {
            while (true)
            {
                var read = reader.Read(buffer, 0, buffer.Length);
                if (read == 0)
                {
                    return;
                }

                lock (sink)
                {
                    sink.Append(buffer, 0, read);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The stream broke or was disposed with the process: keep the partial text.
        }
    }

    /// <summary>LongRunning gives the pump its own thread, so a saturated thread pool cannot delay draining the pipe.</summary>
    private static Task StartOnDedicatedThread(Action pump)
    {
        return Task.Factory.StartNew(pump, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private static string Snapshot(StringBuilder sink)
    {
        lock (sink)
        {
            return sink.ToString();
        }
    }

    private static bool HasExited(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Not guarded by HasExited on purpose: after the root exited, the kill must still reap a grandchild that holds the pipes.</summary>
    private static void TryKillTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException or AggregateException)
        {
            // Already exited or not killable: nothing more to do.
        }
    }
}
