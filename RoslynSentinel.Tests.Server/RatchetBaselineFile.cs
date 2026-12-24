using System;
using System.Collections.Generic;
using System.IO;

namespace RoslynSentinel.Tests.Server;

// RatchetBaselineFile.cs (bodies: Step 2)
public sealed record BaselineWording(string NewEntryPrefix, string StaleEntryPrefix, string FixAdvice, string StaleAdvice, string RewriteAdvice);

public sealed record BaselineDrift(IReadOnlyList<string> NewEntries, IReadOnlyList<string> StaleEntries)
{
    public bool IsEmpty => NewEntries.Count == 0 && StaleEntries.Count == 0;
}

public static class RatchetBaselineFile
{
    public static IReadOnlyList<string> Entries(IEnumerable<string> fileLines)
    {
        throw new NotImplementedException(); // TODO: implement (Step 2)
    }

    public static IReadOnlyList<string> Load(string path)
    {
        throw new NotImplementedException(); // TODO: implement (Step 2)
    }

    public static BaselineDrift Compare(IReadOnlyList<string> current, IReadOnlyList<string> baseline)
    {
        throw new NotImplementedException(); // TODO: implement (Step 2)
    }

    public static string? Describe(BaselineDrift drift, BaselineWording wording)
    {
        throw new NotImplementedException(); // TODO: implement (Step 2)
    }

    public static string RewriteRefused(string path, IReadOnlyList<string> newEntries)
    {
        throw new NotImplementedException(); // TODO: implement (Step 2)
    }

    public static string? TryRewrite(string path, IReadOnlyList<string> fileLines)
    {
        throw new NotImplementedException(); // TODO: implement (Step 2)
    }
}
