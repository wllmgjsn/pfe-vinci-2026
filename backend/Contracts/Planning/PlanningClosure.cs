using backend.Models;

namespace backend.Contracts.Planning;

/// <summary>Closure within the proposed period. A null ActivityType means the entire centre.</summary>
public sealed record PlanningClosure(
    DateOnly StartDate,
    DateOnly EndDate,
    string? Reason,
    ActivityType? ActivityType = null);
