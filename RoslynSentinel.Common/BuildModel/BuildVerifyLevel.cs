using System.Text.Json.Serialization;

namespace RoslynSentinel.Common.BuildModel;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BuildVerifyLevel
{
    // Appended last on purpose: do not renumber. fullBuildThrowaway is the Build default; it runs the
    // same full build as fullBuild but into .roslynsentinel/build/<instance>/ instead of the projects' bin/obj.
    noBuild, quickBuild, fullBuild, fullBuildThrowaway
}
