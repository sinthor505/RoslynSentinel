using System.Text.Json.Serialization;

namespace RoslynSentinel.Engines.BuildTest;

/// <summary>The operations that take the <see cref="BuildGate"/>. Serialized as the member name.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<BuildGateOperation>))]
public enum BuildGateOperation
{
    FullBuild,
    FullBuildThrowaway,
    RunTest,
}
