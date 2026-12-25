using System.Collections.Concurrent;

using Microsoft.CodeAnalysis;

namespace RoslynSentinel.Engines.Core.Lookup;

/// <summary>Detects whether a project is a test project. Results are cached per project file, keyed by
/// path and the file's last-write time, so an edited .csproj is re-read on the next check.</summary>
public static class TestProjectCheck
{
    private static readonly ConcurrentDictionary<string, (DateTime LastWriteUtc, bool IsTest)> Cache =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>"Is this a test project" is checked via the project file referencing
    /// Microsoft.NET.Test.Sdk (the SDK package that actually makes `dotnet test` runnable), not via
    /// referencing nunit.framework: a project can pull in NUnit's assertion library transitively
    /// through a ProjectReference to a real test project without being a test project itself, and
    /// `dotnet test` against such a project fails outright rather than running zero tests.</summary>
    public static bool IsTestProject(Project project)
    {
        var path = project.FilePath;
        if (path is null || !File.Exists(path))
        {
            return false;
        }

        var lastWriteUtc = File.GetLastWriteTimeUtc(path);
        if (Cache.TryGetValue(path, out var cached) && cached.LastWriteUtc == lastWriteUtc)
        {
            return cached.IsTest;
        }

        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }

        var isTest = text.Contains("Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase);
        Cache[path] = (lastWriteUtc, isTest);
        return isTest;
    }
}
