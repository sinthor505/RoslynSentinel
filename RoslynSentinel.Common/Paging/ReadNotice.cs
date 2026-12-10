using System.Text.Json.Serialization;

namespace RoslynSentinel.Common.Paging;

/// <summary>A special case of a source read, reported as the <c>notice</c> field of the read's result.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReadNotice>))]
public enum ReadNotice
{
    /// <summary>The first line of the read is longer than one response holds, so it was returned alone.</summary>
    LineExceedsBudget,
}
