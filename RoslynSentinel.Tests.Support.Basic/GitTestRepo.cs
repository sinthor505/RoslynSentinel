using System.IO.Enumeration;

using System.Diagnostics;
using System.Text;

namespace RoslynSentinel.Tests.Battery.Basic;

/// <summary>
/// Shared git plumbing for tests that build throwaway repos. Plain <see cref="Process"/> (never GitProcess, which is the
/// code under test elsewhere), stdout/stderr drained on dedicated LongRunning threads so a saturated thread pool (parallel fixtures) cannot starve the EOF reads, stdin closed up front, and an isolated config set PER PROCESS through the child's environment
/// (not Environment.SetEnvironmentVariable, which is process-wide and races under parallel fixtures): no system config,
/// no background gc/maintenance/fsmonitor grandchild that could hold the pipes open, no commit signing.
/// </summary>
public static class GitTestRepo
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan EofGrace = TimeSpan.FromSeconds(10);

    /// <summary>True when <c>git --version</c> runs and exits 0.</summary>
    public static bool IsGitAvailable()
    {
        try
        {
            return RunGitRaw(Path.GetTempPath(), "--version").ExitCode == 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or TimeoutException)
        {
            return false;
        }
    }

    /// <summary>Creates <paramref name="directory"/> if needed and makes it a repo with the same result as <c>git init --quiet</c> plus <c>roslynsentinel.inProcessCommit</c> pinned to false (in-process commit route off unless a test opts in). Copies a shared, process-wide template repo built once; falls back to running git in the directory when it already holds a <c>.git</c> (directory or file: a re-init or a linked worktree) or when HOME, USERPROFILE, HOMEDRIVE, HOMEPATH or XDG_CONFIG_HOME differ from the values the template was built under.</summary>
    public static void InitRepo(string directory)
    {
        Directory.CreateDirectory(directory);
        var template = EmptyRepoTemplate.Value;
        var gitMarker = Path.Combine(directory, ".git");
        if (Directory.Exists(gitMarker) || File.Exists(gitMarker) || !CurrentTemplateEnvironment().SequenceEqual(_templateEnvironmentFingerprint))
        {
            RunGit(directory, "init", "--quiet");
            RunGit(directory, "config", "roslynsentinel.inProcessCommit", "false");
            return;
        }

        CopyRepo(template, directory);
    }

    private static readonly EnumerationOptions CopyEnumerationOptions = new() { AttributesToSkip = 0 };

    /// <summary>Recursively copies <paramref name="sourceDirectory"/> into <paramref name="destinationDirectory"/>, including its <c>.git</c> directory; creates directories as needed and clears read-only attributes on every copied file so the copy is writable.</summary>
    public static void CopyRepo(string sourceDirectory, string destinationDirectory)
    {
        Directory.CreateDirectory(destinationDirectory);

        // One directory scan yields files and subdirectories together; AttributesToSkip = 0 keeps hidden/system entries (.git) in the walk, as EnumerateFiles/EnumerateDirectories did.
        var entries = new FileSystemEnumerable<(string Name, bool IsDirectory)>(
            sourceDirectory,
            static (ref FileSystemEntry entry) => (entry.FileName.ToString(), entry.IsDirectory),
            CopyEnumerationOptions);

        List<string>? subDirectoryNames = null;
        foreach (var (name, isDirectory) in entries)
        {
            if (isDirectory)
            {
                (subDirectoryNames ??= []).Add(name);
                continue;
            }

            var destinationFile = Path.Combine(destinationDirectory, name);
            File.Copy(Path.Combine(sourceDirectory, name), destinationFile);
            File.SetAttributes(destinationFile, FileAttributes.Normal);
        }

        if (subDirectoryNames is null)
        {
            return;
        }

        // Sibling branches (e.g. .git/objects/xx) are independent, so their I/O overlaps.
        Parallel.ForEach(subDirectoryNames, name =>
            CopyRepo(Path.Combine(sourceDirectory, name), Path.Combine(destinationDirectory, name)));
    }

    private static readonly string[] TemplateEnvironmentNames = ["HOME", "USERPROFILE", "HOMEDRIVE", "HOMEPATH", "XDG_CONFIG_HOME"];

    // Built once per process; a failed build is retried on the next call (PublicationOnly does not cache exceptions).
    private static readonly Lazy<string> EmptyRepoTemplate = new(BuildEmptyRepoTemplate, LazyThreadSafetyMode.PublicationOnly);

    // Values of TemplateEnvironmentNames when the template was built; InitRepo falls back to git when they differ.
    private static string?[] _templateEnvironmentFingerprint = [];

    private static string?[] CurrentTemplateEnvironment() =>
        TemplateEnvironmentNames.Select(name => Environment.GetEnvironmentVariable(name)).ToArray();

    private static string BuildEmptyRepoTemplate()
    {
        var directory = Path.Combine(Path.GetTempPath(), "rs-initrepo-template-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        _templateEnvironmentFingerprint = CurrentTemplateEnvironment();
        RunTemplateGit(directory, "init", "--quiet");
        RunTemplateGit(directory, "config", "roslynsentinel.inProcessCommit", "false");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteTemplate(directory);
        return directory;
    }

    // Runs git under a scrubbed GIT_* environment so a test that set GIT_DIR or similar process-wide cannot leak into the template.
    private static void RunTemplateGit(string directory, params string[] args)
    {
        var (exitCode, _, stdErr) = RunGitCore(directory, DefaultTimeout, scrubGitEnvironment: true, args);
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed with exit code {exitCode} in '{directory}': {stdErr.Trim()}");
        }
    }

    // Best effort: clears read-only attributes, then deletes the template at process exit.
    private static void DeleteTemplate(string directory)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Leftover temp directory is harmless.
        }
    }

    /// <summary>Runs git and returns trimmed stdout; throws InvalidOperationException (with stderr) on a non-zero exit code.</summary>
    public static string RunGit(string workingDirectory, params string[] args)
    {
        var (exitCode, stdOut, stdErr) = RunGitRaw(workingDirectory, args);
        if (exitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed with exit code {exitCode} in '{workingDirectory}': {stdErr.Trim()}");
        }

        return stdOut.Trim();
    }

    /// <summary>A linked worktree of <paramref name="main"/> on a new branch (absolute paths even when the machine's git config asks for relative ones, which libgit2 cannot open).</summary>
    public static string AddLinkedWorktree(string main, string root, string name, string? branch = null)
    {
        var worktree = Path.Combine(root, name);
        RunGit(main, "-c", "worktree.useRelativePaths=false", "worktree", "add", "--quiet", worktree, "-b", branch ?? name);
        return worktree;
    }

    /// <summary>Stages everything and commits (empty commits allowed) with the subject and an optional trailer paragraph; returns the full sha.</summary>
    public static string CommitAll(string workingDirectory, string subject, string? trailers = null)
    {
        RunGit(workingDirectory, "add", "-A");
        var args = new List<string> { "-c", "user.name=Test", "-c", "user.email=test@example.com", "commit", "--quiet", "--allow-empty", "-m", subject };
        if (trailers is not null)
        {
            args.Add("-m");
            args.Add(trailers);
        }

        RunGit(workingDirectory, [.. args]);
        return RunGit(workingDirectory, "rev-parse", "HEAD");
    }

    /// <summary>Runs git with the default timeout and returns exit code, stdout and stderr regardless of the exit code.</summary>
    public static (int ExitCode, string StdOut, string StdErr) RunGitRaw(string workingDirectory, params string[] args) =>
        RunGitRaw(workingDirectory, DefaultTimeout, args);

    /// <summary>Runs git and returns exit code, stdout and stderr regardless of the exit code; throws TimeoutException (process killed) past <paramref name="timeout"/> or when the pipes do not reach EOF after exit.</summary>
    public static (int ExitCode, string StdOut, string StdErr) RunGitRaw(string workingDirectory, TimeSpan timeout, params string[] args) =>
        RunGitCore(workingDirectory, timeout, scrubGitEnvironment: false, args);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("AsyncFixer", "AsyncFixer04")]
    private static (int ExitCode, string StdOut, string StdErr) RunGitCore(string workingDirectory, TimeSpan timeout, bool scrubGitEnvironment, string[] args)
    {
        // Deliberately not ChildProcessCapture: its pipe reads run on pool threads, which can be starved under a parallel test run (suspected, not proven).
        var psi = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        var environment = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (scrubGitEnvironment)
        {
            // Drop the caller's GIT_* variables and XDG_CONFIG_HOME (a null value removes the variable) so the child sees only the isolated config below.
            foreach (var key in Environment.GetEnvironmentVariables().Keys.Cast<string>())
            {
                if (key.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase) || string.Equals(key, "XDG_CONFIG_HOME", StringComparison.OrdinalIgnoreCase))
                {
                    environment[key] = null;
                }
            }
        }

        // Isolated config, set on THIS child only (race-free under parallel fixtures).
        environment["GIT_CONFIG_NOSYSTEM"] = "1";
        foreach (var (name, value) in GitTestEnvironment.NonInteractive)
        {
            environment[name] = value;
        }

        environment["GIT_CONFIG_COUNT"] = "4";
        environment["GIT_CONFIG_KEY_0"] = "gc.auto";
        environment["GIT_CONFIG_VALUE_0"] = "0";
        environment["GIT_CONFIG_KEY_1"] = "maintenance.auto";
        environment["GIT_CONFIG_VALUE_1"] = "false";
        environment["GIT_CONFIG_KEY_2"] = "core.fsmonitor";
        environment["GIT_CONFIG_VALUE_2"] = "false";
        environment["GIT_CONFIG_KEY_3"] = "commit.gpgsign";
        environment["GIT_CONFIG_VALUE_3"] = "false";
        foreach (var (name, value) in environment)
        {
            if (value is null)
            {
                psi.Environment.Remove(name);
            }
            else
            {
                psi.Environment[name] = value;
            }
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Process.Start returned null for git.");
        process.StandardInput.Close();
        var stdOut = ReadOnDedicatedThread(process.StandardOutput);
        var stdErr = ReadOnDedicatedThread(process.StandardError);

        if (!process.WaitForExit(timeout))
        {
            TryKill(process);
            throw new TimeoutException($"git {string.Join(' ', args)} did not exit within {timeout.TotalSeconds:0}s in '{workingDirectory}' and was killed.");
        }

        var exitedAt = Stopwatch.GetTimestamp();
        if (!Task.WaitAll([stdOut, stdErr], EofGrace))
        {
            throw new TimeoutException(
                $"git {string.Join(' ', args)}: stdout/stderr did not reach EOF within {EofGrace.TotalSeconds:0}s after the process exited " +
                $"(elapsed since exit {Stopwatch.GetElapsedTime(exitedAt).TotalMilliseconds:0} ms, ThreadPool.ThreadCount={ThreadPool.ThreadCount}, PendingWorkItemCount={ThreadPool.PendingWorkItemCount}).");
        }

        return (process.ExitCode, stdOut.Result, stdErr.Result);
    }

    private static Task<string> ReadOnDedicatedThread(StreamReader reader) =>
        Task.Factory.StartNew(
            () =>
            {
                try
                {
                    return reader.ReadToEnd();
                }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
                {
                    return string.Empty;
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

    private static void TryKill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // Already exited or not killable: nothing more to do.
        }
    }
}
