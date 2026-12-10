using backend.Models;

namespace backend.Services;

public enum SaveClosureStatus
{
    Saved,
    NotFound,
    Invalid,
    Conflict
}

public sealed record SaveClosureResult(
    SaveClosureStatus Status,
    IReadOnlyList<Closure>? Closures = null,
    int CancelledSessions = 0,
    int NotifiedClients = 0,
    string? Error = null);
