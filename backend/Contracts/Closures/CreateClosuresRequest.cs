using backend.Models;

namespace backend.Contracts.Closures;

/// <summary>
/// Création de fermetures. ActivityTypes vide ou avec les trois activités : une fermeture de tout le centre ;
/// sinon une fermeture par activité.
/// </summary>
public sealed record CreateClosuresRequest(
    DateOnly? StartDate,
    DateOnly? EndDate,
    string? Reason,
    IReadOnlyList<ActivityType>? ActivityTypes = null);
