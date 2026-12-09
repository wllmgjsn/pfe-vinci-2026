using backend.Models;

namespace backend.Contracts.Closures;

/// <summary>Modification d'une fermeture. ActivityType null = tout le centre.</summary>
public sealed record ClosureRequest(
    DateOnly? StartDate,
    DateOnly? EndDate,
    string? Reason,
    ActivityType? ActivityType = null);
