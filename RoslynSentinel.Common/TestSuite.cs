using System.Text.Json.Serialization;

namespace RoslynSentinel.Common;

/// <summary>RunTest suite: fast skips the [Category("OutOfProcess")] fixtures (they start git/dotnet/powershell processes); full runs everything.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum TestSuite
{
    fast, full
}
