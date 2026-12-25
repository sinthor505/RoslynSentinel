using System;

namespace RoslynSentinel.Tests.Server;

// ReturnShapeClassifier.cs (bodies: Step 3)
public enum ReturnShape { Root, NoResult, RoslynExempt, NamedWithoutRoot, Collection, Primitive, Tuple, Object, Other }

public static class ReturnShapeClassifier
{
    public static ReturnShape Classify(Type declaredReturn)
    {
        static bool IsRoslyn(Type candidate) =>
            candidate.Namespace is { } ns && (ns == "Microsoft.CodeAnalysis" || ns.StartsWith("Microsoft.CodeAnalysis.", StringComparison.Ordinal));

        var type = declaredReturn;

        // Rule 1, unwrap part: Task<T>, ValueTask<T> and Nullable<T> give T, repeated.
        while (type.IsGenericType && !type.IsGenericTypeDefinition)
        {
            var definition = type.GetGenericTypeDefinition();
            if (definition == typeof(System.Threading.Tasks.Task<>) || definition == typeof(System.Threading.Tasks.ValueTask<>) || definition == typeof(Nullable<>))
            {
                type = type.GetGenericArguments()[0];
            }
            else
            {
                break;
            }
        }

        // Rule 1: void, Task, ValueTask.
        if (type == typeof(void) || type == typeof(System.Threading.Tasks.Task) || type == typeof(System.Threading.Tasks.ValueTask))
        {
            return ReturnShape.NoResult;
        }

        // Rule 2: object.
        if (type == typeof(object))
        {
            return ReturnShape.Object;
        }

        // Rule 3: generic type parameter.
        if (type.IsGenericParameter)
        {
            return ReturnShape.Other;
        }

        // Rule 4: System.Tuple or System.ValueTuple.
        if (type.Namespace == "System" && (type.Name == "Tuple" || type.Name == "ValueTuple" || type.Name.StartsWith("Tuple`", StringComparison.Ordinal) || type.Name.StartsWith("ValueTuple`", StringComparison.Ordinal)))
        {
            return ReturnShape.Tuple;
        }

        // Rule 5: assignable to IOperationSuccess, or to IOperationResult until its last implementer has moved.
        if (typeof(RoslynSentinel.Common.ResultContract.IOperationSuccess).IsAssignableFrom(type) || typeof(RoslynSentinel.Common.ResultContract.IOperationResult).IsAssignableFrom(type))
        {
            return ReturnShape.Root;
        }

        // Rule 6: arrays, by element type.
        if (type.IsArray)
        {
            return IsRoslyn(type.GetElementType()!) ? ReturnShape.RoslynExempt : ReturnShape.Collection;
        }

        // Rule 7: Roslyn types.
        if (IsRoslyn(type))
        {
            return ReturnShape.RoslynExempt;
        }

        // Rule 8: declared in a RoslynSentinel.* assembly.
        if (type.Assembly.GetName().Name is { } assemblyName && assemblyName.StartsWith("RoslynSentinel.", StringComparison.Ordinal))
        {
            return type.IsEnum ? ReturnShape.Primitive : ReturnShape.NamedWithoutRoot;
        }

        // Rule 9: string.
        if (type == typeof(string))
        {
            return ReturnShape.Primitive;
        }

        // Rule 10: collections (IEnumerable).
        if (typeof(System.Collections.IEnumerable).IsAssignableFrom(type))
        {
            if (type.IsGenericType)
            {
                var typeArguments = type.GetGenericArguments();
                if (IsRoslyn(typeArguments[^1]))
                {
                    return ReturnShape.RoslynExempt;
                }
            }

            return ReturnShape.Collection;
        }

        // Rule 11: primitive, enum, or System value type.
        if (type.IsPrimitive || type.IsEnum || (type.IsValueType && type.Namespace == "System"))
        {
            return ReturnShape.Primitive;
        }

        // Rule 12: anything else.
        return ReturnShape.Other;
    }

    public static bool IsViolation(ReturnShape shape) =>
        shape is ReturnShape.NamedWithoutRoot or ReturnShape.Collection or ReturnShape.Primitive or ReturnShape.Tuple or ReturnShape.Object or ReturnShape.Other;

    public static string Label(ReturnShape shape) => shape switch
    {
        ReturnShape.Root => "root",
        ReturnShape.NoResult => "none",
        ReturnShape.RoslynExempt => "roslyn",
        ReturnShape.NamedWithoutRoot => "named-no-root",
        ReturnShape.Collection => "collection",
        ReturnShape.Primitive => "primitive",
        ReturnShape.Tuple => "tuple",
        ReturnShape.Object => "object",
        ReturnShape.Other => "other",
        _ => throw new ArgumentOutOfRangeException(nameof(shape)),
    };
}
