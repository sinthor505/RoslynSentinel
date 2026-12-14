using Microsoft.Extensions.DependencyInjection;

using RoslynSentinel.Common;
using RoslynSentinel.Common.ToolSurface;
using RoslynSentinel.Server.Advanced;
using RoslynSentinel.Tests.Harness;

namespace RoslynSentinel.Tests.ModelEval;

/// <summary>The edit arms of the edit-tool comparison; see <see cref="EditArmToolSurface"/>.</summary>
public enum EditArm
{
    /// <summary>Variable unset: the unchanged surface, offering both ReplaceSnippet and ReplaceRange.</summary>
    Default,

    /// <summary>The model sees ReplaceSnippet as its only edit tool.</summary>
    ReplaceSnippet,

    /// <summary>The model sees ReplaceRange as its only edit tool.</summary>
    ReplaceRange,

    /// <summary>The model sees EditSnippets (batch-only) as its only edit tool.</summary>
    EditSnippets,
}

/// <summary>
/// The shared edit-arm switch for the model-eval fixtures that compare edit tools (todo-punchlist #12). The environment
/// variable <see cref="EnvVar"/> selects one of three arms in which the model sees exactly one edit tool
/// (ReplaceSnippet, ReplaceRange or EditSnippets); unset keeps the surface unchanged, so every other run is unaffected.
/// An unknown value throws, so a typo cannot silently run the wrong arm.
/// </summary>
public static class EditArmToolSurface
{
    /// <summary>Environment variable that selects the edit arm.</summary>
    public const string EnvVar = "ROSLYNSENTINEL_MODELEVAL_EDIT_ARM";

    /// <summary>Unset, empty or whitespace gives <see cref="EditArm.Default"/>; the three arm names (trimmed, case-insensitive) give that arm; anything else throws.</summary>
    public static EditArm Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return EditArm.Default;
        }

        var trimmed = value.Trim();
        foreach (var arm in new[] { EditArm.ReplaceSnippet, EditArm.ReplaceRange, EditArm.EditSnippets })
        {
            if (string.Equals(trimmed, arm.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                return arm;
            }
        }

        throw new ArgumentException(
            $"Unknown {EnvVar} value '{value}'. Valid values: ReplaceSnippet, ReplaceRange, EditSnippets (or leave it unset for the default surface).",
            nameof(value));
    }

    /// <summary>The tool names the arm excludes from its surface. Fresh set per call.</summary>
    public static HashSet<string> ArmHiddenTools(EditArm arm) =>
        arm switch
        {
            EditArm.ReplaceSnippet => new HashSet<string>(["ReplaceRange"], StringComparer.OrdinalIgnoreCase),
            EditArm.ReplaceRange => new HashSet<string>(["ReplaceSnippet"], StringComparer.OrdinalIgnoreCase),
            EditArm.EditSnippets => new HashSet<string>(["ReplaceSnippet", "ReplaceRange"], StringComparer.OrdinalIgnoreCase),
            _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase),
        };

    /// <summary>
    /// The Advanced surface for the arm and an explicit toolset value (no environment read, so tests do not mutate the
    /// environment): the base eval toolset minus <see cref="ArmHiddenTools"/>. Neither base lists EditSnippets, so that
    /// arm adds it.
    /// </summary>
    public static ToolsetResolveResult Resolve(EditArm arm, string? toolsetValue) =>
        ModelEvalSurface.Resolve(
            ChainEvalToolSurface.BaseToolsetName(toolsetValue),
            arm == EditArm.EditSnippets ? ["EditSnippets"] : null,
            [.. ArmHiddenTools(arm)]);

    /// <summary>
    /// The Advanced tool registration for a <c>configureToolSurface</c> callback: reads <see cref="EnvVar"/> and
    /// <see cref="ChainEvalToolSurface.ToolsetEnvVar"/>, logs the arm, and registers the surface. With the Default arm the
    /// result equals the default registration of <c>ModelEvalMcpEnvironment</c>.
    /// </summary>
    public static void RegisterAdvanced(IMcpServerBuilder mcpBuilder, IServiceCollection services)
    {
        var arm = Parse(Environment.GetEnvironmentVariable(EnvVar));
        LogArm(arm);

        var toolsetValue = Environment.GetEnvironmentVariable(ChainEvalToolSurface.ToolsetEnvVar);
        ChainEvalToolSurface.LogSurface(toolsetValue);
        mcpBuilder.AddRoslynSentinelToolsAdvanced(services, Resolve(arm, toolsetValue));
        AddArmTextPatch(services, arm);
    }

    /// <summary>
    /// The Basic surface for the arm: <c>eval-lean</c> plus <paramref name="additions"/> minus <see cref="ArmHiddenTools"/>,
    /// with EditSnippets added for that arm. The toolset environment variable is not read.
    /// </summary>
    public static ToolsetResolveResult ResolveBasic(EditArm arm, params string[] additions) =>
        ModelEvalSurface.Resolve(
            ToolSurfaceNames.EvalLean,
            arm == EditArm.EditSnippets ? [.. additions, "EditSnippets"] : additions,
            [.. ArmHiddenTools(arm)]);

    /// <summary>
    /// The Basic tool registration for a <c>configureToolSurface</c> callback: reads <see cref="EnvVar"/>, logs the arm, and
    /// registers the surface. With the Default arm the result equals <see cref="ModelEvalToolSurfaces.Basic"/>.
    /// </summary>
    public static void RegisterBasic(IMcpServerBuilder mcpBuilder, IServiceCollection services) =>
        RegisterBasicWith()(mcpBuilder, services);

    /// <summary><see cref="RegisterBasic"/> plus the tools a fixture's prompts, asserts or metrics need.</summary>
    public static Action<IMcpServerBuilder, IServiceCollection> RegisterBasicWith(params string[] additions) =>
        (mcpBuilder, services) =>
        {
            var arm = Parse(Environment.GetEnvironmentVariable(EnvVar));
            LogArm(arm);

            mcpBuilder.AddRoslynSentinelToolsBasic(services, ResolveBasic(arm, additions));
            AddArmTextPatch(services, arm);
        };

    /// <summary>
    /// The text rewrites that take a hidden edit tool's name out of the other tools' model-visible text. Only the
    /// ReplaceRange arm has any (todo-punchlist #52: ReplaceRange's description and ReadFile's showLineEndings
    /// description named ReplaceSnippet, a tool that arm cannot call); every other arm returns an empty list, so its
    /// surface is unchanged. Each phrase is the exact source text in WorkspaceTools.cs; the arm test asserts the name is gone.
    /// </summary>
    // TODO: audit the other error texts a ReplaceRange call can return for a ReplaceSnippet mention (only the CS0103 missing-callee hint is made arm-conditional), and give the EditSnippets arm the same description strip
    public static IReadOnlyList<(string Phrase, string Replacement)> ArmTextRewrites(EditArm arm) =>
        arm == EditArm.ReplaceRange
            ?
            [
                ("; use ReplaceSnippet for small exact text.", "."),
                ("never paste it into ReplaceSnippet", "never paste it into ReplaceRange"),
            ]
            : [];

    /// <summary>Registers the arm's <see cref="ArmTextRewrites"/> as a schema patch; registers nothing for an arm with no rewrites.</summary>
    public static void AddArmTextPatch(IServiceCollection services, EditArm arm)
    {
        var rewrites = ArmTextRewrites(arm);
        if (rewrites.Count > 0)
        {
            services.AddSingleton<IToolSchemaPatch>(new TextRewriteToolSchemaPatch($"EditArm{arm}Text", rewrites));
        }
    }

    private static void LogArm(EditArm arm) =>
        TestContext.Out.WriteLine(
            arm == EditArm.Default
                ? "Edit arm: Default (lean surface unchanged)"
                : $"Edit arm: {arm}");
}
