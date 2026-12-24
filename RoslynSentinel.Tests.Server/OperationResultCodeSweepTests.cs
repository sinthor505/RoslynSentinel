using System.Reflection;
using System.Text.Json.Serialization;

using RoslynSentinel.Common.ResultContract;
using RoslynSentinel.Tools.Core;

namespace RoslynSentinel.Tests.Server;

// Step 7 of plan_result_envelope_status_rules.md (D37, D45): reflection over every production RoslynSentinel assembly that
// Tests.Server can load. Both allowlists only shrink: an entry that no longer matches a violation fails its test as stale,
// so a fixed type must leave its entry behind. Assemblies are loaded by name, as in OperationResultFactsTests.
[TestFixture]
[Category("Ratchet")]
public class OperationResultCodeSweepTests
{
    private const int MinimumImplementers = 40;

    private static readonly string[] RootAssemblyNames =
    {
        "RoslynSentinel.Common",
        "RoslynSentinel.Git",
        "RoslynSentinel.Engines.Core",
        "RoslynSentinel.Engines.Basic",
        "RoslynSentinel.Engines.Advanced",
        "RoslynSentinel.Engines.BuildTest",
        "RoslynSentinel.Engines.Analysis",
        "RoslynSentinel.Engines.Modernization",
        "RoslynSentinel.Engines.Core.Workspace",
        "RoslynSentinel.Services.Core",
        "RoslynSentinel.Services.Basic",
        "RoslynSentinel.Services.Advanced",
        "RoslynSentinel.Tools.Core",
        "RoslynSentinel.Tools.Basic",
        "RoslynSentinel.Tools.Advanced",
        "RoslynSentinel.Tools.Experimental",
        "RoslynSentinel.Rendering",
        "RoslynSentinel.Server.Advanced",
        "RoslynSentinel.AgentLoop",
    };

    // Success-only IOperationResult types: they cannot fail, so they need no Code of their own (D45).
    private static readonly string[] SuccessOnlyTypes =
    {
        "RoslynSentinel.Engines.Basic.AddConstructorParameterCascadeResult",
        "RoslynSentinel.Engines.Core.Support.DiagnosticSummary",
"RoslynSentinel.Engines.Basic.SignatureEdit.ChangeSignatureResult",
        "RoslynSentinel.Engines.Core.Navigation.InterfaceCoverageResult",
    };

    // Public types with a serialized ResultError member (D37). Entries are "Type.Member". Engine-internal records and
    // OffloadPointerResult are listed here until they stop carrying one.
    private static readonly string[] ResultErrorMemberAllowlist =
    {
        // Common: the validate-then-apply carrier that services turn into an envelope; it is not a wire payload.
        "RoslynSentinel.Common.EditApplication.ApplyOutcome.Error",
        // Server.Advanced: the offload pointer carries the nested error body on purpose (plan_result_envelope_status_rules Step 2).
        "RoslynSentinel.Server.Advanced.Paging.OffloadPointerResult.ErrorData",
        // Tools.Core: the tool response envelope's own error slot; the one place a ResultError is meant to be on the wire.
        "RoslynSentinel.Tools.Core.Envelope.SentinelCallToolResult`1.ErrorData",
        // Engines.Basic: engine-internal records, not wire payloads.
        "RoslynSentinel.Engines.Basic.CallerRewriteResult.Refusal",
        "RoslynSentinel.Engines.Basic.CopyAndObsoleteCheckResult.Refusal",
        "RoslynSentinel.Engines.Basic.CopyAndObsoleteEditResult.Refusal",
        "RoslynSentinel.Engines.Basic.CopyAndObsoleteMigrationResult.Refusal",
        "RoslynSentinel.Engines.Basic.TestCategoryPlan.Error",
        "RoslynSentinel.Engines.Basic.TestCategoryProjectApplyResult.Error",
    };

    [Test]
    public void IOperationResultImplementers_DeclareACode()
    {
        var types = ProductionTypes().ToList();
        Assert.That(types.Count(IsOperationResultImplementer), Is.GreaterThan(MinimumImplementers), "the scan found too few IOperationResult types, so the production assemblies did not load");

        var codeGetter = typeof(IOperationResult).GetProperty(nameof(IOperationResult.Code))!.GetGetMethod()!;
        var offenders = types
            .Where(IsOperationResultImplementer)
            .Where(type => ResolvesToInterfaceDefaultCode(type, codeGetter))
            .Select(type => type.FullName!)
            .ToList();

        var violations = offenders.Except(SuccessOnlyTypes, StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToList();
        var stale = SuccessOnlyTypes.Except(offenders, StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToList();

        Assert.That(violations, Is.Empty, "IOperationResult types that do not declare Code:\n" + string.Join("\n", violations));
        Assert.That(stale, Is.Empty, "SuccessOnlyTypes entries that no longer lack Code (remove them):\n" + string.Join("\n", stale));
    }

    [Test]
    public void PublicTypes_HaveNoSerializedResultErrorMember()
    {
        var types = ProductionTypes().ToList();
        Assert.That(types.Count(IsOperationResultImplementer), Is.GreaterThan(MinimumImplementers), "the scan found too few IOperationResult types, so the production assemblies did not load");

        var offenders = types
            .Where(type => type.IsVisible)
            .SelectMany(SerializedResultErrorMembers)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToList();

        var violations = offenders.Except(ResultErrorMemberAllowlist, StringComparer.Ordinal).ToList();
        var stale = ResultErrorMemberAllowlist.Except(offenders, StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToList();

        Assert.That(violations, Is.Empty, "public types with a serialized ResultError member (not in the allowlist):\n" + string.Join("\n", violations));
        Assert.That(stale, Is.Empty, "ResultErrorMemberAllowlist entries that no longer match a member (remove them):\n" + string.Join("\n", stale));
    }

    private static IEnumerable<Type> ProductionTypes() =>
        RootAssemblyNames.Select(Assembly.Load).SelectMany(LoadableTypes);

    private static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>();
        }
    }

    private static bool IsOperationResultImplementer(Type type) =>
        (type.IsClass || type.IsValueType) && !type.IsAbstract
        && typeof(IOperationResult).IsAssignableFrom(type);

    // True when the interface map resolves the Code getter to the interface's own default body, i.e. the type declares no
    // Code of its own, neither directly, on a base class, nor explicitly.
    private static bool ResolvesToInterfaceDefaultCode(Type type, MethodInfo codeGetter)
    {
        var map = type.GetInterfaceMap(typeof(IOperationResult));
        var index = Array.IndexOf(map.InterfaceMethods, codeGetter);
        return index >= 0 && map.TargetMethods[index].DeclaringType == typeof(IOperationResult);
    }

    private static IEnumerable<string> SerializedResultErrorMembers(Type type)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (var property in type.GetProperties(flags))
        {
            if (property.PropertyType == typeof(ResultError) && !IsJsonIgnoredAlways(property))
            {
                yield return $"{type.FullName}.{property.Name}";
            }
        }

        foreach (var field in type.GetFields(flags))
        {
            if (field.FieldType == typeof(ResultError) && !IsJsonIgnoredAlways(field))
            {
                yield return $"{type.FullName}.{field.Name}";
            }
        }
    }

    private static bool IsJsonIgnoredAlways(MemberInfo member) =>
        member.GetCustomAttribute<JsonIgnoreAttribute>() is { Condition: JsonIgnoreCondition.Always };
}
