using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.Core.CompilationWarmup;

/// <summary>Appends one CSV row per finished compilation warm-up pass to warmup-passes.csv beside the solution.</summary>
internal sealed class CompilationWarmupMetricsLog
{
    private const string FileName = "warmup-passes.csv";
    private const string Header = "utc,trigger,depth,state,startedUtc,projectsCompiled,treesBound,compilationsMs,modelsMs,workspaceVersion,pid,serverVersion";
    private static readonly TimeSpan[] RetryDelays =
    {
        TimeSpan.FromMilliseconds(20),
        TimeSpan.FromMilliseconds(40),
        TimeSpan.FromMilliseconds(80),
        TimeSpan.FromMilliseconds(160),
    };
    private static readonly char[] EscapeChars = { ',', '"', '\r', '\n' };
    private static readonly string ServerVersion = typeof(CompilationWarmupMetricsLog).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;

    private readonly string? _directoryOverride;
    private readonly Action<TimeSpan> _sleep;

    /// <summary>Creates a log. <paramref name="directoryOverride"/> replaces the solution-relative folder (tests); <paramref name="sleep"/> replaces the retry delay (tests).</summary>
    public CompilationWarmupMetricsLog(string? directoryOverride = null, Action<TimeSpan>? sleep = null)
    {
        _directoryOverride = directoryOverride;
        _sleep = sleep ?? new Action<TimeSpan>(Thread.Sleep);
    }

    /// <summary>Appends one row for the finished pass. Returns false when no row was written. Never throws.</summary>
    public bool Append(string? solutionFilePath, CompilationWarmupSnapshot snapshot)
    {
        try
        {
            var directory = ResolveDirectory(solutionFilePath);
            if (directory is null)
            {
                return false;
            }

            Directory.CreateDirectory(directory);
            return WriteWithRetry(Path.Combine(directory, FileName), BuildRow(snapshot));
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (NotSupportedException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private string? ResolveDirectory(string? solutionFilePath)
    {
        if (!string.IsNullOrEmpty(_directoryOverride))
        {
            return _directoryOverride;
        }

        if (string.IsNullOrEmpty(solutionFilePath))
        {
            return null;
        }

        var solutionDirectory = Path.GetDirectoryName(solutionFilePath);
        return solutionDirectory is null ? null : Path.Combine(solutionDirectory, ".roslynsentinel", "metrics");
    }

    /// <summary>Tries the write up to RetryDelays.Length + 1 times, sleeping between attempts on sharing violations.</summary>
    private bool WriteWithRetry(string path, string row)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                WriteOnce(path, row);
                return true;
            }
            catch (IOException) when (attempt < RetryDelays.Length)
            {
                _sleep(RetryDelays[attempt]);
            }
            catch (IOException)
            {
                return false;
            }
        }
    }

    /// <summary>Writes the header (when the file is empty) and the row in one write.</summary>
    private static void WriteOnce(string path, string row)
    {
        using var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        var text = stream.Length == 0 ? Header + "\r\n" + row : row;
        var bytes = new UTF8Encoding(false).GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }

    private static string BuildRow(CompilationWarmupSnapshot snapshot)
    {
        var fields = new[]
        {
            DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            snapshot.Trigger?.ToString(),
            snapshot.Depth.ToString(),
            snapshot.State.ToString(),
            snapshot.StartedUtc?.ToString("o", CultureInfo.InvariantCulture),
            FormatNumber(snapshot.Result?.ProjectsCompiled),
            FormatNumber(snapshot.Result?.TreesBound),
            FormatNumber(snapshot.Result?.CompilationsMs),
            FormatNumber(snapshot.Result?.ModelsMs),
            FormatNumber(snapshot.WorkspaceVersion),
            FormatNumber(Environment.ProcessId),
            ServerVersion,
        };
        return string.Join(",", Array.ConvertAll(fields, Escape)) + "\r\n";
    }

    private static string FormatNumber(object? value)
    {
        return value is null ? string.Empty : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
    }

    private static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value.IndexOfAny(EscapeChars) < 0)
        {
            return value;
        }

        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
