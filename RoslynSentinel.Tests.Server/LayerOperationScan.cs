using System;
using System.Collections.Generic;
using System.Reflection;

namespace RoslynSentinel.Tests.Server;

// LayerOperationScan.cs (bodies: Step 4)
public enum ResultLayer { Engine, Service }

public sealed record OperationMethod(string AssemblyShortName, string TypeName, string MethodName, Type ReturnType);

public static class LayerOperationScan
{
    public static IReadOnlyList<string> ProjectNames(string repoRoot, ResultLayer layer)
    {
        var names = new List<string>();
        foreach (string dir in System.IO.Directory.GetDirectories(repoRoot))
        {
            string name = System.IO.Path.GetFileName(dir);
            bool wanted = layer == ResultLayer.Engine
                ? name == "RoslynSentinel.Git" || name.StartsWith("RoslynSentinel.Engines.", StringComparison.Ordinal)
                : name.StartsWith("RoslynSentinel.Services.", StringComparison.Ordinal);
            if (wanted && System.IO.File.Exists(System.IO.Path.Combine(dir, name + ".csproj")))
            {
                names.Add(name);
            }
        }

        names.Sort(StringComparer.Ordinal);
        return names;
    }

    public static IReadOnlyList<OperationMethod> Operations(IEnumerable<Type> types)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var result = new List<OperationMethod>();
        foreach (Type type in types)
        {
            bool layerType = type.Name.EndsWith("Engine", StringComparison.Ordinal) || type.Name.EndsWith("Service", StringComparison.Ordinal);
            if (!type.IsClass || !type.IsVisible || !layerType)
            {
                continue;
            }

            string assemblyShortName = type.Assembly.GetName().Name ?? string.Empty;
            if (assemblyShortName.StartsWith("RoslynSentinel.", StringComparison.Ordinal))
            {
                assemblyShortName = assemblyShortName["RoslynSentinel.".Length..];
            }

            foreach (MethodInfo method in type.GetMethods(flags))
            {
                if (method.IsSpecialName
                    || method.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), inherit: false)
                    || method.GetBaseDefinition().DeclaringType == typeof(object))
                {
                    continue;
                }

                result.Add(new OperationMethod(assemblyShortName, type.Name, method.Name, method.ReturnType));
            }
        }

        result.Sort((a, b) => string.CompareOrdinal(
            a.AssemblyShortName + "|" + a.TypeName + "|" + a.MethodName,
            b.AssemblyShortName + "|" + b.TypeName + "|" + b.MethodName));
        return result;
    }
}
