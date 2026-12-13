using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using RoslynSentinel.Common;
using RoslynSentinel.Common.Lifecycle;
using RoslynSentinel.Common.Paths;
using RoslynSentinel.Common.Utilities;
using RoslynSentinel.Common.WorkspaceManagement;

namespace RoslynSentinel.Engines.BuildTest;

/// <summary>Where one saved test run is on disk; every path is relative to the solution root, with forward slashes.</summary>
public sealed record TestRunFiles(string Directory, string ResultsFile, string FailureDirectory, List<string> ConsoleLogs);

/// <summary>The stamp written to a run folder's run.json.</summary>
public sealed record TestRunRecord(string RunId, DateTime StartedUtc, string? Commit, ToolScope Scope, string? ScopeName, TestSuite Suite, string? Filter);

/// <summary>
/// Writes one test run into its own folder under <see cref="RuntimeStateRetention.TestRunsDirectory"/>: run.json,
/// results.json (one row per line, failed rows first), failures/NNN.txt and one console log per project. Saving is
/// best effort: the first failure is kept in <see cref="FailureCause"/> and only cancellation is thrown.
/// DTO-EXEMPT: writer.
/// </summary>
public sealed class TestRunFileStore
{
    private const string RunFileName = "run.json";
    private const string ResultsFileName = "results.json";
    private const string FailureFolderName = "failures";
    private const string ConsoleLogExtension = ".console.log";

    private static readonly JsonSerializerOptions FileJsonOptions = new(SharedJsonOptions.Compact)
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly string? _solutionRoot;
    private readonly string? _runDirectory;
    private readonly List<string> _consoleLogs = [];

    private TestRunFileStore(string? solutionRoot, string runId)
    {
        RunId = runId;
        if (string.IsNullOrWhiteSpace(solutionRoot))
        {
            FailureCause = "no solution root is available";
            return;
        }

        _solutionRoot = solutionRoot;
        _runDirectory = Path.Combine(RuntimeStateRetention.TestRunsDirectory(solutionRoot), runId);
    }

    /// <summary>The run folder's name: the UTC start time and 8 random hex characters.</summary>
    public string RunId { get; }

    /// <summary>Path-free cause of the first failed write; null while every write has succeeded.</summary>
    public string? FailureCause { get; private set; }

    /// <summary>Creates the run folder, and testruns/.gitignore when it is missing.</summary>
    public static async Task<TestRunFileStore> CreateAsync(string? solutionRoot, DateTime startedUtc, CancellationToken cancellationToken = default)
    {
        var runId = startedUtc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture) + "_" + Guid.NewGuid().ToString("N")[..8];
        var store = new TestRunFileStore(solutionRoot, runId);
        await store.TrySaveAsync(async () =>
        {
            System.IO.Directory.CreateDirectory(Path.Combine(store._runDirectory!, FailureFolderName));
            var gitIgnore = Path.Combine(RuntimeStateRetention.TestRunsDirectory(store._solutionRoot!), ".gitignore");
            if (!File.Exists(gitIgnore))
            {
                await store.WriteFileAsync(gitIgnore, "*" + Environment.NewLine, cancellationToken);
            }
        });
        return store;
    }

    /// <summary>Writes &lt;project&gt;.console.log: stdout then stderr under headings.</summary>
    public async Task WriteConsoleLogAsync(string projectName, string stdout, string stderr, CancellationToken cancellationToken = default)
    {
        await TrySaveAsync(async () =>
        {
            var path = Path.Combine(_runDirectory!, projectName + ConsoleLogExtension);
            var text = new StringBuilder()
                .AppendLine("=== stdout ===").AppendLine(stdout)
                .AppendLine("=== stderr ===").AppendLine(stderr)
                .ToString();
            await WriteFileAsync(path, text, cancellationToken);
            _consoleLogs.Add(RelativeToRoot(path));
        });
    }

    /// <summary>
    /// Returns the rows in the same order, each failed row carrying the path of its failure file. The files are written by
    /// <see cref="WriteAsync"/>. Rows are returned unchanged when <see cref="FailureCause"/> is set.
    /// </summary>
    public List<TestCaseResult> AssignDetailFiles(IReadOnlyList<TestCaseResult> rows)
    {
        if (FailureCause is not null)
        {
            return [.. rows];
        }

        var failureDirectory = RelativeToRoot(Path.Combine(_runDirectory!, FailureFolderName));
        var number = 0;
        return rows
            .Select(row => row.Outcome == TestOutcome.Failed
                ? row with { DetailFile = $"{failureDirectory}/{(++number).ToString("000", CultureInfo.InvariantCulture)}.txt" }
                : row)
            .ToList();
    }

    /// <summary>Writes the failure files, results.json and run.json; returns null when <see cref="FailureCause"/> is set.</summary>
    public async Task<TestRunFiles?> WriteAsync(TestRunRecord record, IReadOnlyList<TestCaseResult> rows, CancellationToken cancellationToken = default)
    {
        TestRunFiles? files = null;
        await TrySaveAsync(async () =>
        {
            var failureDirectory = Path.Combine(_runDirectory!, FailureFolderName);
            foreach (var row in rows.Where(r => r.DetailFile is not null))
            {
                await WriteFileAsync(Path.Combine(failureDirectory, Path.GetFileName(row.DetailFile!)), FailureText(row), cancellationToken);
            }

            var resultsPath = Path.Combine(_runDirectory!, ResultsFileName);
            await WriteFileAsync(resultsPath, ResultsText(rows), cancellationToken);
            await WriteFileAsync(Path.Combine(_runDirectory!, RunFileName), JsonSerializer.Serialize(record, FileJsonOptions), cancellationToken);

            files = new TestRunFiles(RelativeToRoot(_runDirectory!), RelativeToRoot(resultsPath), RelativeToRoot(failureDirectory), [.. _consoleLogs]);
        });
        return files;
    }

    private static string ResultsText(IReadOnlyList<TestCaseResult> rows)
    {
        var lines = rows
            .Where(r => r.Outcome == TestOutcome.Failed)
            .Concat(rows.Where(r => r.Outcome != TestOutcome.Failed))
            .Select(r => JsonSerializer.Serialize(r, FileJsonOptions));
        var text = new StringBuilder().AppendLine("[");
        var joined = string.Join("," + Environment.NewLine, lines);
        if (joined.Length > 0)
        {
            text.AppendLine(joined);
        }

        return text.AppendLine("]").ToString();
    }

    private static string FailureText(TestCaseResult row) => new StringBuilder()
        .Append("test: ").AppendLine(row.TestName)
        .Append("class: ").AppendLine(row.ClassName)
        .Append("project: ").AppendLine(row.ProjectName)
        .AppendLine()
        .AppendLine("message:").AppendLine(row.ErrorMessage)
        .AppendLine()
        .AppendLine("stack trace:").AppendLine(row.ErrorStackTrace)
        .AppendLine()
        .AppendLine("output:").AppendLine(row.Output)
        .ToString();

    private async Task TrySaveAsync(Func<Task> save)
    {
        if (FailureCause is not null)
        {
            return;
        }

        try
        {
            await save();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            FailureCause = WorkspaceReloadCause.Sanitize(ex);
        }
    }

    private Task WriteFileAsync(string path, string content, CancellationToken cancellationToken) =>
        FileIoHelper.WriteAllTextAsync(new FilePathWrapper(path, _solutionRoot, validated: true), content, cancellationToken);

    private string RelativeToRoot(string path) => Path.GetRelativePath(_solutionRoot!, path).Replace('\\', '/');
}
