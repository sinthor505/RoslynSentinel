using System.Collections.Concurrent;
using System.Reflection;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Core;

/// <summary>Finds the hint appliers and renderers by reflection (loading <c>RoslynSentinel.Services.Basic</c> by name).</summary>
public static class HintDiscovery
{
    private const string BasicAssemblyName = "RoslynSentinel.Services.Basic";

    private static readonly Lazy<IReadOnlyList<Type>> CandidateTypes = new(() => LoadCandidateTypes());
    private static readonly Lazy<Dictionary<Type, IReadOnlyList<object>>> AppliersByResult = new(() => ScanImplementations(typeof(IResultHintApplier<>)));
    private static readonly Lazy<Dictionary<Type, IReadOnlyList<object>>> RenderersByFact = new(() => ScanImplementations(typeof(IEngineHintRenderer<>)));
    private static readonly ConcurrentDictionary<Type, object> Instances = new();
    private static readonly ConcurrentDictionary<Type, Func<object, object>?> ApplierInvokers = new();
    private static readonly ConcurrentDictionary<Type, Func<object, string?>?> RendererInvokers = new();
    /// <summary>Every <see cref="IResultHintApplier{TResult}"/> implementation for <paramref name="resultType"/>; uniqueness tests assert <c>Count == 1</c>.</summary>
    public static IReadOnlyList<object> FindAppliers(Type resultType)
    {
        return AppliersByResult.Value.TryGetValue(resultType, out var appliers) ? appliers : Array.Empty<object>();
    }

    /// <summary>Every <see cref="IEngineHintRenderer{TFact}"/> implementation for <paramref name="factType"/>; uniqueness tests assert <c>Count == 1</c>.</summary>
    public static IReadOnlyList<object> FindRenderers(Type factType)
    {
        return RenderersByFact.Value.TryGetValue(factType, out var renderers) ? renderers : Array.Empty<object>();
    }

    /// <summary>One sentence per fact; a fact with no renderer is omitted after a warning, a null sentence is omitted silently.</summary>
    public static IReadOnlyList<string> RenderHints(IReadOnlyList<IEngineHint> hints)
    {
        var sentences = new List<string>(hints.Count);
        foreach (var hint in hints)
        {
            var factType = hint.GetType();
            var render = GetRendererInvoker(factType);
            if (render is null)
            {
                HintRenderingGuard.Warn?.Invoke($"No IEngineHintRenderer is registered for {factType.Name}; the hint is omitted.");
                continue;
            }

            var sentence = render(hint);
            if (sentence is not null)
            {
                sentences.Add(sentence);
            }
        }

        return sentences;
    }

    // internal (not public): ToolResultBuilder in this assembly is the only caller; the contract types stay public.
    /// <summary>The delegate that applies the first <see cref="IResultHintApplier{TResult}"/> for <paramref name="resultType"/>, or null when none is registered.</summary>
    internal static Func<object, object>? GetApplierInvoker(Type resultType)
    {
        return ApplierInvokers.GetOrAdd(resultType, t => BuildApplierInvoker(t));
    }

    private static Func<object, string?>? GetRendererInvoker(Type factType)
    {
        return RendererInvokers.GetOrAdd(factType, t => BuildRendererInvoker(t));
    }

    private static Func<object, object>? BuildApplierInvoker(Type resultType)
    {
        var appliers = FindAppliers(resultType);
        if (!typeof(IHasEngineHints).IsAssignableFrom(resultType) || appliers.Count == 0)
        {
            return null;
        }

        var factory = typeof(HintDiscovery).GetMethod(nameof(MakeApplierInvoker), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(resultType);
        return (Func<object, object>?)factory.Invoke(null, [appliers[0]]);
    }

    private static Func<object, object> MakeApplierInvoker<TResult>(object applier) where TResult : IHasEngineHints
    {
        var typed = (IResultHintApplier<TResult>)applier;
        return value => typed.ApplyHints((TResult)value);
    }

    private static Func<object, string?>? BuildRendererInvoker(Type factType)
    {
        var renderers = FindRenderers(factType);
        if (!typeof(IEngineHint).IsAssignableFrom(factType) || renderers.Count == 0)
        {
            return null;
        }

        var factory = typeof(HintDiscovery).GetMethod(nameof(MakeRendererInvoker), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(factType);
        return (Func<object, string?>?)factory.Invoke(null, [renderers[0]]);
    }

    private static Func<object, string?> MakeRendererInvoker<TFact>(object renderer) where TFact : IEngineHint
    {
        var typed = (IEngineHintRenderer<TFact>)renderer;
        return fact => typed.Render((TFact)fact);
    }

    private static Dictionary<Type, IReadOnlyList<object>> ScanImplementations(Type openGeneric)
    {
        var byArgument = new Dictionary<Type, List<(string Name, object Instance)>>();
        foreach (var type in CandidateTypes.Value)
        {
            foreach (var contract in type.GetInterfaces())
            {
                if (!contract.IsGenericType || contract.GetGenericTypeDefinition() != openGeneric)
                {
                    continue;
                }

                var argument = contract.GetGenericArguments()[0];
                if (!byArgument.TryGetValue(argument, out var list))
                {
                    list = new();
                    byArgument[argument] = list;
                }

                list.Add((type.FullName ?? type.Name, Instances.GetOrAdd(type, t => Activator.CreateInstance(t)!)));
            }
        }

        var result = new Dictionary<Type, IReadOnlyList<object>>();
        foreach (var (argument, entries) in byArgument)
        {
            var ordered = entries.OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
            if (ordered.Count > 1)
            {
                HintRenderingGuard.Warn?.Invoke($"{openGeneric.Name.Split('`')[0]}<{argument.Name}> has {ordered.Count} implementations ({string.Join(", ", ordered.Select(e => e.Name))}); using {ordered[0].Name}.");
            }

            result[argument] = ordered.Select(e => e.Instance).ToList();
        }

        return result;
    }

    private static List<Type> LoadCandidateTypes()
    {
        var assemblies = new List<Assembly> { typeof(HintDiscovery).Assembly };
        try
        {
            assemblies.Add(Assembly.Load(new AssemblyName(BasicAssemblyName)));
        }
        catch (Exception ex) when (ex is IOException or BadImageFormatException)
        {
            HintRenderingGuard.Warn?.Invoke($"{BasicAssemblyName} could not be loaded ({ex.Message}); its hint appliers and renderers are not registered.");
        }

        var types = new List<Type>();
        foreach (var assembly in assemblies)
        {
            types.AddRange(GetLoadableTypes(assembly).Where(IsCandidate));
        }

        return types;
    }

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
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

    private static bool IsCandidate(Type type)
    {
        return type.IsClass && !type.IsAbstract && type.IsPublic && !type.ContainsGenericParameters
            && type.GetConstructor(Type.EmptyTypes) is not null;
    }
}
