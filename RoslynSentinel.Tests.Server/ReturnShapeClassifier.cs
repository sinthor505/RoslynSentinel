using System;

namespace RoslynSentinel.Tests.Server;

// ReturnShapeClassifier.cs (bodies: Step 3)
public enum ReturnShape { Root, NoResult, RoslynExempt, NamedWithoutRoot, Collection, Primitive, Tuple, Object, Other }

public static class ReturnShapeClassifier
{
    public static ReturnShape Classify(Type declaredReturn)
    {
        throw new NotImplementedException(); // TODO: implement (Step 3)
    }

    public static bool IsViolation(ReturnShape shape)
    {
        throw new NotImplementedException(); // TODO: implement (Step 3)
    }

    public static string Label(ReturnShape shape)
    {
        throw new NotImplementedException(); // TODO: implement (Step 3)
    }
}
