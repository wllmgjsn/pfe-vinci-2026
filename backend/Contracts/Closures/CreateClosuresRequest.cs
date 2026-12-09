using backend.Models;

namespace backend.Contracts.Closures;

/// <summary>
/// Creates closures. An empty ActivityTypes list or a list containing all three activities creates one centre-wide closure.
/// Otherwise, it creates one closure per activity.
/// </summary>
public sealed record CreateClosuresRequest(
    DateOnly? StartDate,
    DateOnly? EndDate,
    string? Reason,
    IReadOnlyList<ActivityType>? ActivityTypes = null);
