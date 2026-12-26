using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Core.EditApplication;

/// <summary>
/// Removes a method parameter that every call passes the same constant to: the body declares it as a local and the parameter
/// and its arguments are removed, all in one proposed change. A shape that cannot be done this way throws and names the reason.
/// </summary>
public interface IConstantParameterInliner
{
    Task<InlinedParameterChange> InlineConstantParameterAsync(FilePathWrapper filePath, string methodName, string parameterName, string? containerName = null, string? contextSnippet = null, string? lineBefore = null, string? lineAfter = null, CancellationToken cancellationToken = default);
}

/// <summary>The proposed change of <see cref="IConstantParameterInliner"/>.</summary>
public record InlinedParameterChange : ProposedChange
{
    /// <summary>The expression the body's local is initialized with (the constant every call passes).</summary>
    public required string ConstantText { get; init; }

    /// <summary>The number of calls whose argument was checked.</summary>
    public required int CallSiteCount { get; init; }

    /// <summary>False when the body did not use the parameter, so no local was declared.</summary>
    public required bool LocalDeclared { get; init; }

    /// <summary>True when the body writes the parameter; the local keeps those writes working.</summary>
    public required bool ParameterReassigned { get; init; }
}
