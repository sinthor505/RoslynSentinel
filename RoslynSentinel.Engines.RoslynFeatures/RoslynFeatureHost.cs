using System.Composition.Hosting;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CodeFixes;
using Microsoft.CodeAnalysis.CodeRefactorings;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Host.Mef;

namespace RoslynSentinel.Engines.RoslynFeatures;

/// <summary>
/// Built-in Roslyn Features providers (refactorings, code fixes, analyzers) keyed by <see cref="ProviderKey"/>.
/// The MEF container is composed on the first lookup, never at construction or registration.
/// </summary>
public sealed class RoslynFeatureHost
{
    private readonly IEnumerable<CodeRefactoringProvider> _extraRefactorings;
    private readonly Lazy<Registry> _registry;

    public static RoslynFeatureHost Instance { get; } = new(Array.Empty<CodeRefactoringProvider>());

    // Test seam: extra refactorings are appended under ProviderKey(Refactoring, type full name).
    internal RoslynFeatureHost(IEnumerable<CodeRefactoringProvider> extraRefactorings)
    {
        _extraRefactorings = extraRefactorings;
        _registry = new Lazy<Registry>(Compose, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public bool TryGetRefactoring(ProviderKey key, out CodeRefactoringProvider provider)
    {
        if (key.Kind == RoslynFeatureKind.Refactoring && _registry.Value.Refactorings.TryGetValue(key.Name, out var lazy))
        {
            provider = lazy.Value;
            return true;
        }
        provider = null!;
        return false;
    }

    public bool TryGetCodeFix(ProviderKey key, out CodeFixProvider provider)
    {
        if (key.Kind == RoslynFeatureKind.CodeFix && _registry.Value.CodeFixes.TryGetValue(key.Name, out var lazy))
        {
            provider = lazy.Value;
            return true;
        }
        provider = null!;
        return false;
    }

    public bool TryGetAnalyzer(ProviderKey key, out DiagnosticAnalyzer provider)
    {
        if (key.Kind == RoslynFeatureKind.Analyzer && _registry.Value.Analyzers.TryGetValue(key.Name, out var lazy))
        {
            provider = lazy.Value;
            return true;
        }
        provider = null!;
        return false;
    }

    public IReadOnlyList<ProviderKey> Keys(RoslynFeatureKind kind)
    {
        var registry = _registry.Value;
        IEnumerable<string> names = kind switch
        {
            RoslynFeatureKind.Refactoring => registry.Refactorings.Keys,
            RoslynFeatureKind.CodeFix => registry.CodeFixes.Keys,
            RoslynFeatureKind.Analyzer => registry.Analyzers.Keys,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
        return names.Order(StringComparer.Ordinal).Select(n => new ProviderKey(kind, n)).ToList();
    }

    private Registry Compose()
    {
        var container = new ContainerConfiguration().WithAssemblies(MefHostServices.DefaultAssemblies).CreateContainer();

        var refactorings = new Dictionary<string, Lazy<CodeRefactoringProvider>>(StringComparer.Ordinal);
        foreach (var export in container.GetExports<Lazy<CodeRefactoringProvider, IDictionary<string, object>>>())
        {
            if (!IsCSharp(export.Metadata))
                continue;
            var exported = export;
            Add(refactorings, RoslynFeatureKind.Refactoring, NameOf(export.Metadata), new Lazy<CodeRefactoringProvider>(() => exported.Value));
        }
        foreach (var extra in _extraRefactorings)
        {
            var provider = extra;
            Add(refactorings, RoslynFeatureKind.Refactoring, provider.GetType().FullName ?? provider.GetType().Name, new Lazy<CodeRefactoringProvider>(() => provider));
        }

        var codeFixes = new Dictionary<string, Lazy<CodeFixProvider>>(StringComparer.Ordinal);
        foreach (var export in container.GetExports<Lazy<CodeFixProvider, IDictionary<string, object>>>())
        {
            if (!IsCSharp(export.Metadata))
                continue;
            var exported = export;
            Add(codeFixes, RoslynFeatureKind.CodeFix, NameOf(export.Metadata), new Lazy<CodeFixProvider>(() => exported.Value));
        }

        var analyzers = new Dictionary<string, Lazy<DiagnosticAnalyzer>>(StringComparer.Ordinal);
        var assemblies = new[]
        {
            typeof(Microsoft.CodeAnalysis.Completion.CompletionService).Assembly,
            Assembly.Load("Microsoft.CodeAnalysis.CSharp.Features"),
        };
        foreach (var type in assemblies.SelectMany(LoadableTypes))
        {
            if (type.IsAbstract || !typeof(DiagnosticAnalyzer).IsAssignableFrom(type))
                continue;
            if (!type.GetCustomAttributes<DiagnosticAnalyzerAttribute>().Any(a => a.Languages.Contains(LanguageNames.CSharp)))
                continue;
            if (type.GetConstructor(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, Type.EmptyTypes) is null)
                continue;
            var analyzerType = type;
            Add(analyzers, RoslynFeatureKind.Analyzer, type.FullName ?? type.Name,
                new Lazy<DiagnosticAnalyzer>(() => (DiagnosticAnalyzer)Activator.CreateInstance(analyzerType, true)!));
        }

        return new Registry(refactorings, codeFixes, analyzers);
    }

    private static void Add<T>(Dictionary<string, Lazy<T>> map, RoslynFeatureKind kind, string name, Lazy<T> value)
    {
        if (!map.TryAdd(name, value))
            throw new InvalidOperationException($"Duplicate Roslyn feature provider key: kind {kind}, name '{name}'.");
    }

    private static string NameOf(IDictionary<string, object> metadata)
        => metadata.TryGetValue("Name", out var name) ? name?.ToString() ?? "" : "";

    private static bool IsCSharp(IDictionary<string, object> metadata)
        => metadata.TryGetValue("Languages", out var languages)
            && (languages is string[] array ? array.Contains(LanguageNames.CSharp) : languages?.ToString() == LanguageNames.CSharp);

    private static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.OfType<Type>().ToList();
        }
    }

    private sealed record Registry(
        Dictionary<string, Lazy<CodeRefactoringProvider>> Refactorings,
        Dictionary<string, Lazy<CodeFixProvider>> CodeFixes,
        Dictionary<string, Lazy<DiagnosticAnalyzer>> Analyzers);
}
