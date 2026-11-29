using System.Text.Json.Serialization;
using RoslynSentinel.Common;

namespace RoslynSentinel.Engines.Basic;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ExtractionErrorPolicy
{
    rejectAll,
    keepValid
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ExtractionWarningKind
{
    HashIfRegion,
    DuplicatedCompanion,
    LeftBehindMember
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ExtractionRefusalReason
{
    StaticSource,
    PrimaryConstructor,
    SeveralConstructors,
    ListedMemberNotMethod,
    SharedMutableState,
    UnsupportedMethodShape,
    UnsupportedSourceShape,
    TargetAlreadyExists,
    WrapperFieldNameTaken
}

public record ExtractionWarning(ExtractionWarningKind Kind, string MemberName, FilePathWrapper FilePath, int Line, string Detail);

public record MemberExtractionResult(DocumentChangeSet Changes, IReadOnlyList<ExtractionWarning> Warnings);

public sealed record ExtractionRefusalDetail(ExtractionRefusalReason Reason, string Detail);

public sealed class ExtractionRefusedException : ToolException
{
    private readonly string _detail;

    public ExtractionRefusedException(ExtractionRefusalReason reason, string detail) : base(MessageFor(reason, detail))
    {
        Reason = reason;
        _detail = detail;
    }

    public ExtractionRefusalReason Reason { get; }

    public override string ErrorCode => ToolErrorCode.TargetIneligible;

    public override IReadOnlyList<object>? StructuredDetail => new object[] { new ExtractionRefusalDetail(Reason, _detail) };

    private static string MessageFor(ExtractionRefusalReason reason, string detail) => reason switch
    {
        ExtractionRefusalReason.StaticSource => $"The source class is static: {detail}",
        ExtractionRefusalReason.PrimaryConstructor => $"The source class uses a primary constructor: {detail}",
        ExtractionRefusalReason.SeveralConstructors => $"The source class declares several instance constructors: {detail}",
        ExtractionRefusalReason.ListedMemberNotMethod => $"A listed member is not a method: {detail}",
        ExtractionRefusalReason.SharedMutableState => $"A field is referenced by both the source and the extracted class and is not const or constructor-assigned readonly: {detail}",
        ExtractionRefusalReason.UnsupportedMethodShape => $"A listed method is an iterator, ref-returning, abstract, extern, or a partial method without a body: {detail}",
        ExtractionRefusalReason.UnsupportedSourceShape => $"The source class is partial, nested, generic, or has a base list: {detail}",
        ExtractionRefusalReason.TargetAlreadyExists => $"The target class or file already exists: {detail}",
        ExtractionRefusalReason.WrapperFieldNameTaken => $"The source class already has a member or constructor parameter with the name of the wrapper field the extraction adds: {detail}",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, "Unknown extraction refusal reason.")
    };
}
