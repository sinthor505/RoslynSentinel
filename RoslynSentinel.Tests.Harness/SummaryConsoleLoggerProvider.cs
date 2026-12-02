using Microsoft.Extensions.Logging;

namespace RoslynSentinel.Tests.ModelEval;

/// <summary>
/// Console-only provider for the default (brief) model-eval output: prints each turn's metrics line
/// (cut off before the reasoning and reply text) and the run-finished line, nothing else. The full
/// text stays in agent.log and transcript.json, whose providers are untouched.
/// </summary>
public sealed class SummaryConsoleLoggerProvider : ILoggerProvider
{
    private const string RunnerCategorySuffix = "ModelAgentRunner";
    private const string ReasoningMarker = " Reasoning: ";

    public ILogger CreateLogger(string categoryName)
    {
        return categoryName.EndsWith(RunnerCategorySuffix, StringComparison.Ordinal)
            ? new SummaryLogger()
            : NullLogger.Instance;
    }

    public void Dispose()
    {
    }

    /// <summary>The console text for one runner log line, or null when the line is not part of the summary.</summary>
    public static string? Summarize(string message)
    {
        if (message.StartsWith("Agent run finished:", StringComparison.Ordinal))
        {
            return message;
        }

        if (message.StartsWith("Turn ", StringComparison.Ordinal) && message.Contains(": model responded in ", StringComparison.Ordinal))
        {
            var cut = message.IndexOf(ReasoningMarker, StringComparison.Ordinal);
            return cut < 0 ? message : message[..cut];
        }

        return null;
    }

    private sealed class SummaryLogger : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel != LogLevel.Information)
            {
                return;
            }

            if (Summarize(formatter(state, exception)) is { } line)
            {
                Console.Out.WriteLine(line);
            }
        }
    }

    private sealed class NullLogger : ILogger
    {
        public static readonly NullLogger Instance = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => false;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
        }
    }
}
