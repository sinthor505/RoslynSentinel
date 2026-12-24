using RoslynSentinel.Common.Configuration;

namespace RoslynSentinel.Common.Envelope;

/// <summary>Key layout of a tool response body on the wire; see <see cref="WireShapeOptions"/>.</summary>
public enum WireShapeKind
{
    /// <summary>Today's envelope keys, unchanged.</summary>
    Default,

    /// <summary>One data slot: the payload is under <c>data</c> and error fields are top-level.</summary>
    SingleData,
}

/// <summary>
/// Startup switch for the wire shape of tool responses: the <c>--wire-shape</c> flag first, then the
/// <c>ROSLYNSENTINEL_WIRE_SHAPE</c> environment variable. Values are <c>default</c> and <c>single-data</c>.
/// Read-only after startup.
/// </summary>
// TODO: stays in Common because the Common stayer WirePaths reads Selected; re-check in 6e
[StartupSettingGroup("Wire shape")]
public static class WireShapeOptions
{
    public static readonly StartupSetting<WireShapeKind> ShapeSetting = StartupSetting.Enum<WireShapeKind>("--wire-shape", "ROSLYNSENTINEL_WIRE_SHAPE", WireShapeKind.Default, "Key layout of tool response bodies (default keeps today's keys; single-data puts the payload under data and error fields at the top level).", SettingScope.Server);

    /// <summary>The shape selected at startup.</summary>
    public static WireShapeKind Selected => ShapeSetting.Value;

    /// <summary>Parses --wire-shape (falling back to ROSLYNSENTINEL_WIRE_SHAPE) into <see cref="Selected"/>. Call once at process startup.</summary>
    public static void Configure(string[] args)
    {
        StartupSettings.ConfigureGroup(typeof(WireShapeOptions), args);
    }
}
