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
        throw new NotImplementedException(); // TODO: implement (Step 4)
    }

    public static IReadOnlyList<OperationMethod> Operations(IEnumerable<Type> types)
    {
        throw new NotImplementedException(); // TODO: implement (Step 4)
    }
}
