namespace backend.Services;

public enum ClientAnonymizationStatus { Anonymized, NotFound, AlreadyAnonymized, Blocked }

public sealed record ClientAnonymizationBlocker(string Code, int Count);

public sealed record ClientAnonymizationResult(
    ClientAnonymizationStatus Status,
    IReadOnlyList<ClientAnonymizationBlocker>? Blockers = null);
