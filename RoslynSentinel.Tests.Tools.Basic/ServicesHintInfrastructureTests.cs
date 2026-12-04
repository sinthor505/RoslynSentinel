using System.Reflection;
using System.Text.Json.Serialization;
using RoslynSentinel.Common;
using RoslynSentinel.Common.EngineHints;
using RoslynSentinel.Engines.Basic;
using RoslynSentinel.Services.Basic;
using RoslynSentinel.Services.Core;
using RoslynSentinel.Tools.Basic;

namespace RoslynSentinel.Tests.Tools.Basic;

// Not parallel: this fixture sets the process-wide static HintRenderingGuard.Strict and HintRenderingGuard.Warn, and both test
// assemblies run fixtures in parallel. Its setup saves both and its teardown restores both.
[TestFixture]
[NonParallelizable]
public class ServicesHintInfrastructureTests
{
    // Production assemblies only, so the test-local fakes of other fixtures are not counted.
    private static readonly Assembly[] ProductionAssemblies =
    [
        typeof(IEngineHint).Assembly,              // RoslynSentinel.Common
        typeof(DocHint).Assembly,                  // RoslynSentinel.Engines.Basic
        typeof(DocumentationTools).Assembly,       // RoslynSentinel.Tools.Basic
        typeof(HintDiscovery).Assembly,            // RoslynSentinel.Services.Core
        typeof(DocTrailerHintRendering).Assembly,  // RoslynSentinel.Services.Basic
    ];

    private bool _previousStrict;
    private Action<string>? _previousWarn;
    private List<string> _warnings = new();

    [SetUp]
    public void SaveAndInstallWarnCollector()
    {
        _previousStrict = HintRenderingGuard.Strict;
        _previousWarn = HintRenderingGuard.Warn;
        _warnings = new List<string>();
        HintRenderingGuard.Warn = _warnings.Add;
    }

    [TearDown]
    public void RestoreStrictAndWarn()
    {
        HintRenderingGuard.Strict = _previousStrict;
        HintRenderingGuard.Warn = _previousWarn;
    }

    [Test]
    public void EveryFactType_HasExactlyOneRenderer()
    {
        var factTypes = ConcreteTypes().Where(type => typeof(IEngineHint).IsAssignableFrom(type)).ToList();
        Assert.That(factTypes, Is.Not.Empty, "the scan found no IEngineHint type, so it is looking in the wrong assemblies");

        var offenders = factTypes
            .Select(type => (Type: type, Count: HintDiscovery.FindRenderers(type).Count))
            .Where(pair => pair.Count != 1)
            .Select(pair => $"{pair.Type.FullName} has {pair.Count} renderer(s)")
            .ToList();
        Assert.That(offenders, Is.Empty, "every IEngineHint type needs exactly one IEngineHintRenderer:\n" + string.Join("\n", offenders));
    }

    [Test]
    public void EveryHintResult_HasExactlyOneApplier()
    {
        var resultTypes = ConcreteTypes().Where(IsFactResult).ToList();
        Assert.That(resultTypes, Is.Not.Empty, "the scan found no IHasFacts type, so it is looking in the wrong assemblies");

        var offenders = resultTypes
            .Select(type => (Type: type, Count: HintDiscovery.FindAppliers(type).Count))
            .Where(pair => pair.Count != 1)
            .Select(pair => $"{pair.Type.FullName} has {pair.Count} applier(s)")
            .ToList();
        Assert.That(offenders, Is.Empty, "every IHasFacts type needs exactly one IResultHintApplier:\n" + string.Join("\n", offenders));
    }

    [Test]
    public void NoHintMemberReachableFromWireSchema()
    {
        // Roots: the DTOs the Tools.Basic tool methods return, plus every hint-carrying result type.
        var roots = ToolReturnTypes()
            .Concat(ConcreteTypes().Where(IsFactResult))
            .SelectMany(UnwrapGenerics)
            .Where(IsRoslynType)
            .ToHashSet();
        Assert.That(roots, Is.Not.Empty, "the scan found no wire DTO, so it is looking in the wrong assembly");

        // One level down: the property types of the roots, so a hint list held by a wire DTO's member is reached too.
        var members = new HashSet<Type>(roots);
        foreach (var root in roots)
        {
            foreach (var property in PublicProperties(root))
            {
                foreach (var inner in UnwrapGenerics(property.PropertyType).Where(IsRoslynType))
                {
                    members.Add(inner);
                }
            }
        }

        // Flag rule: a public property is a hint member when (a) its type is, or holds, an IEngineHint (the Facts list),
        // (b) it is named HintsRendered, or (c) its type is DocumentationOutcome, whatever its name. Only by type for Outcome:
        // RoslynSentinel.Common.BuildModel.BuildResult.Outcome is a build outcome and a legitimate wire field, so a property
        // named Outcome of any other type is not flagged.
        var offenders = new List<string>();
        foreach (var member in members)
        {
            foreach (var property in PublicProperties(member))
            {
                var carriesHints = CarriesEngineHint(property.PropertyType);
                var isHintNamed = property.Name == "HintsRendered";
                var isDocumentationOutcome = property.PropertyType == typeof(DocumentationOutcome);
                if ((carriesHints || isHintNamed || isDocumentationOutcome) && property.GetCustomAttribute<JsonIgnoreAttribute>() is null)
                {
                    offenders.Add($"{member.FullName}.{property.Name}");
                }
            }
        }

        Assert.That(offenders, Is.Empty, "hint members must be [JsonIgnore] so they never reach the wire:\n" + string.Join("\n", offenders));
    }

    [Test]
    public void Builder_CallsApplyHints_ForEveryFactCarryingType()
    {
        var result = new DocTrailerIdResult
        {
            Id = "missing",
            Exists = false,
            Message = "No doc.",
            Facts = [new DocHint(DocHintKey.IdNotFound)],
        };

        var envelope = ToolResultBuilder.Build(result, Fold);

        Assert.That(envelope.IsError, Is.False);
        var rendered = envelope.SuccessData as DocTrailerIdResult;
        Assert.That(rendered, Is.Not.Null, "the success data is the engine result itself");
        Assert.That(rendered!.HintsRendered, Is.True, "the builder applied the discovered applier");
        Assert.That(_warnings, Is.Empty, "no missing applier, so nothing warns");
    }

    [Test]
    public void Builder_NoApplier_LeavesResultUnrenderedAndWarns()
    {
        HintRenderingGuard.Strict = false;
        var result = new UnappliedHintResult(new DocHint(DocHintKey.IdNotFound));

        var envelope = ToolResultBuilder.Build(result, _ => null);

        Assert.That(envelope.SuccessData, Is.SameAs(result), "with no applier the result is returned as built");
        Assert.That(result.HintsRendered, Is.False);
        Assert.That(_warnings, Is.Not.Empty, "a fact-carrying result with no applier warns");
    }

    // The error rule of the Tools.Basic fold: a result with Error set is an InvalidArgument error, anything else succeeds.
    private static ResultError? Fold(DocTrailerIdResult result) =>
        result.Error is null ? null : new ResultError(ToolErrorCode.InvalidArgument, result.Error);

    // Every concrete class in the production assemblies.
    private static IEnumerable<Type> ConcreteTypes() =>
        ProductionAssemblies.SelectMany(LoadableTypes).Where(type => type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters);

    // A result type that carries facts. Outcome types (IOperationResult, IOperationError) are not hint results and are excluded.
    private static bool IsFactResult(Type type) =>
        typeof(IHasFacts).IsAssignableFrom(type)
        && !typeof(IOperationResult).IsAssignableFrom(type)
        && !typeof(IOperationError).IsAssignableFrom(type);

    // Return types of the public [McpServerTool] methods of the [McpServerToolType] classes in Tools.Basic.
    private static IEnumerable<Type> ToolReturnTypes()
    {
        foreach (var type in LoadableTypes(typeof(DocumentationTools).Assembly))
        {
            if (!type.GetCustomAttributes().Any(attribute => attribute.GetType().Name == "McpServerToolTypeAttribute"))
            {
                continue;
            }

            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (method.GetCustomAttributes().Any(attribute => attribute.GetType().Name == "McpServerToolAttribute"))
                {
                    yield return method.ReturnType;
                }
            }
        }
    }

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

    // Task<T>, SentinelCallToolResult<T>, IReadOnlyList<T> and similar reduce to their type arguments, recursively.
    private static IEnumerable<Type> UnwrapGenerics(Type type)
    {
        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments())
            {
                foreach (var inner in UnwrapGenerics(argument))
                {
                    yield return inner;
                }
            }
        }
        else if (type.HasElementType)
        {
            foreach (var inner in UnwrapGenerics(type.GetElementType()!))
            {
                yield return inner;
            }
        }
        else
        {
            yield return type;
        }
    }

    private static bool IsRoslynType(Type type) => type.Assembly.GetName().Name?.StartsWith("RoslynSentinel", StringComparison.Ordinal) == true;

    private static IEnumerable<PropertyInfo> PublicProperties(Type type) => type.GetProperties(BindingFlags.Public | BindingFlags.Instance);

    // True when the type is an IEngineHint or holds one (a list of them, an array of them).
    private static bool CarriesEngineHint(Type type) =>
        typeof(IEngineHint).IsAssignableFrom(type)
        || (type.IsGenericType && type.GetGenericArguments().Any(CarriesEngineHint))
        || (type.HasElementType && CarriesEngineHint(type.GetElementType()!));

    // A result type that carries hints but has no applier registered anywhere; it is not in any production assembly.
    private sealed class UnappliedHintResult : IHasFacts
    {
        public UnappliedHintResult(params IEngineHint[] hints)
        {
            Facts = hints;
        }

        public IReadOnlyList<IEngineHint> Facts { get; }

        public bool HintsRendered { get; }
    }
}
