namespace RoslynSentinel.Common.Configuration;

/// <summary>Marks a setting group class whose removed <see cref="Flag"/> is refused as an unknown flag and names the replacement flag(s).</summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class RemovedFlagAttribute(string flag, string replacement) : Attribute
{
    public string Flag { get; } = flag;

    /// <summary>The flag to use instead; comma separated when several (for example "--toolset,--tools").</summary>
    public string Replacement { get; } = replacement;
}
