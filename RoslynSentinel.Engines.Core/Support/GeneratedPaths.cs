namespace RoslynSentinel.Engines.Core.Support;

/// <summary>Recognizes generated source files by their path.</summary>
public static class GeneratedPaths
{
    /// <summary>True for a generated or designer file name, or a path inside an obj folder.</summary>
    public static bool IsGeneratedPath(string path)
    {
        var name = Path.GetFileName(path);
        if (name.EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".g.i.cs", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith(".Designer.cs", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var objSegment = Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar;
        return path.Contains(objSegment, StringComparison.OrdinalIgnoreCase);
    }
}
