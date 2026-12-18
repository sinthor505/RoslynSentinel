using System.Text.Json.Serialization;

using RoslynSentinel.Common.Paths;

namespace RoslynSentinel.Engines.Advanced.Meta;

/// <summary>A method that the result-unwrap refactoring refused to convert, with the reason.</summary>
public record ResultUnwrapRefusal(FilePathWrapper FilePath, string Method, ResultUnwrapRefusalReason Reason, int Line);

/// <summary>Why a method was refused by the result-unwrap refactoring.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ResultUnwrapRefusalReason
{
    /// <summary>The return shape is not one the refactoring understands.</summary>
    ReturnShapeNotSupported,

    /// <summary>The method is synchronous, so there is no task to unwrap.</summary>
    SynchronousMethod,

    /// <summary>The method body has a shape the refactoring cannot rewrite.</summary>
    UnsupportedMethodShape,

    /// <summary>A catch clause is present and cannot be converted.</summary>
    CatchNotSupported,

    /// <summary>A throw sits inside a catch that remains after conversion.</summary>
    ThrowInsideRemainingCatch,

    /// <summary>The result envelope type appears in a payload position.</summary>
    EnvelopeInPayload,

    /// <summary>The method calls the envelope but does not forward it, so it is not a forwarder.</summary>
    CallerNotForwarder,

    /// <summary>The named method was not found in the class.</summary>
    MethodNotFound,
}

/// <summary>The planned result-unwrap change set: file texts, converted method names and refusals.</summary>
public record ResultUnwrapPlan(
    IReadOnlyDictionary<FilePathWrapper, string> Changes,
    IReadOnlyList<string> Converted,
    IReadOnlyList<ResultUnwrapRefusal> Refused);
