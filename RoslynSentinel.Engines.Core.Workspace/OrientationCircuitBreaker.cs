using System.Text.Json.Serialization;

using Microsoft.Extensions.Logging;

using RoslynSentinel.Common.CallGuards;
using RoslynSentinel.Common.EngineHints;

namespace RoslynSentinel.Engines.Core.Workspace;

public class OrientationCircuitBreaker : IAutomaticCircuitBreaker
{
    private readonly ILogger _logger;

    public OrientationCircuitBreaker(ILogger logger, int tripThreshold = 10)
    {
        _logger = logger;
        _orientationBreakerTripThreshold = tripThreshold;
    }

    private readonly int _orientationBreakerTripThreshold;
    private readonly Lock _orientationBreakerLock = new();
    private bool _orientationBreakerOpen;
    private int _consecutiveZeroMatchSearches;

    /// <summary>
    /// Records a SearchSolutionText outcome; trips after the configured trip threshold
    /// consecutive zero-match calls. Returns true only on the call that flips the breaker open.
    /// </summary>
    public bool RecordSearchOutcome(int matchCount)
    {
        lock (_orientationBreakerLock)
        {
            if (matchCount > 0)
            {
                _consecutiveZeroMatchSearches = 0;
                return false;
            }

            _consecutiveZeroMatchSearches++;
            if (_consecutiveZeroMatchSearches >= _orientationBreakerTripThreshold && !_orientationBreakerOpen)
            {
                _orientationBreakerOpen = true;
                _logger.LogWarning(
                    "Orientation breaker TRIPPED after {Count} consecutive zero-match SearchSolutionText calls.",
                    _consecutiveZeroMatchSearches);
                return true;
            }

            return false;
        }
    }

    /// <summary>True when the orientation breaker is currently restricting tool calls to the orienting allowlist.</summary>
    public bool IsTripped()
    {
        lock (_orientationBreakerLock)
        {
            return _orientationBreakerOpen;
        }
    }

    /// <summary>The listing step while the breaker is tripped; empty otherwise.</summary>
    [JsonIgnore]
    public IReadOnlyList<IEngineHint> Facts => IsTripped() ? [new HaltHint(HaltHintKey.ListWorkspace)] : [];

    /// <summary>Why calls are refused and what ends it; names no tool. Null when not tripped.</summary>
    public string? StateMessage()
    {
        lock (_orientationBreakerLock)
        {
            if (!_orientationBreakerOpen)
            {
                return null;
            }

            return $"Text search is disabled after {_consecutiveZeroMatchSearches} consecutive searches returned no matches. " +
                   "Other calls are refused until listing the solution, outlining a file or reading a file succeeds.";
        }
    }

    /// <summary>Clears the orientation breaker and its zero-match streak. Called automatically by the request filter -> no manual reset tool.</summary>
    public void Reset()
    {
        lock (_orientationBreakerLock)
        {
            _orientationBreakerOpen = false;
            _consecutiveZeroMatchSearches = 0;
        }
    }
}
