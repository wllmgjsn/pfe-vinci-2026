namespace backend.Contracts.Planning;

/// <summary>
/// UC46: how far the planning goes. CoveredUntil is the date of the last session (null when there is none);
/// RequiredUntil is today + the booking horizon, in Brussels time.
/// </summary>
public sealed record PlanningCoverageResponse(
    DateOnly? CoveredUntil,
    DateOnly RequiredUntil,
    bool IsSufficient);
