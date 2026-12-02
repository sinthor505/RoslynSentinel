namespace RoslynSentinel.Services.Core;

/// <summary>A named role a hint sentence points the caller at.</summary>
public enum HintRole
{
    DocTrailers,
}

/// <summary>The tool and fixed arguments that fill a <see cref="HintRole"/>.</summary>
public sealed record HintRoleEntry(string ToolName, IReadOnlyDictionary<string, string> FixedArguments);

/// <summary>The role table: which tool call a hint role stands for.</summary>
public static class HintRoles
{
    private static readonly IReadOnlyDictionary<HintRole, HintRoleEntry> Table = new Dictionary<HintRole, HintRoleEntry>
    {
        [HintRole.DocTrailers] = new HintRoleEntry("ProjectDoc", new Dictionary<string, string> { ["action"] = "trailers" }),
    };

    public static HintRoleEntry Get(HintRole role)
    {
        return Table.TryGetValue(role, out var entry)
            ? entry
            : throw new ArgumentOutOfRangeException(nameof(role), role, "No hint role table entry for this role.");
    }
}
