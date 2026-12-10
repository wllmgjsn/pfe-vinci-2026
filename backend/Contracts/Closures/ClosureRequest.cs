using backend.Models;

namespace backend.Contracts.Closures;

/// <summary>Update a closure. A null ActivityType means the entire centre.</summary>
public sealed record ClosureRequest(
    DateOnly? StartDate,
    DateOnly? EndDate,
    string? Reason,
    ActivityType? ActivityType = null);
