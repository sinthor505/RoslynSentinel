using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Services.Core.Navigation;

// Retry facts shared by the navigation services. Deliberately not named *Service: these are not operations.
public static class NavigationRetries
{
    // The one includeTests retry: the caller's own call with includeTests: true.
    // Not verified (hidden hits are counted, not listed), so no first hit.
    public static RetryInputsHint HiddenTestRetry() => new(new Dictionary<string, string> { ["includeTests"] = "true" }, []);
}
