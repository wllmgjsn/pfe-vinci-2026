using backend.Models;

namespace backend.Contracts.Planning;

/// <summary>Fermeture de la période proposée. ActivityType null = tout le centre.</summary>
public sealed record PlanningClosure(
    DateOnly StartDate,
    DateOnly EndDate,
    string? Reason,
    ActivityType? ActivityType = null);
