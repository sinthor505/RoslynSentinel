using RoslynSentinel.Common.Data;

namespace RoslynSentinel.Common.CallGuards;

/// <summary>Snapshot of circuit breaker state returned by get_breaker_status.</summary>
public record BreakerStatusReport(
    bool Open,
    string Severity,
    string Directive,
    DirectiveKind DirectiveKind,
    int ConsecutiveFailureStreak,
    int TotalAttempts,
    int TotalFailures,
    double FailureRatePct,
    int WeightedRollbackScore,
    int StreakTripThreshold,
    int RollbackScoreTripThreshold,
    double RateTripThresholdPct,
    int RateMinAttempts
);

