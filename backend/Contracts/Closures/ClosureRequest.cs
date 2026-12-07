namespace backend.Contracts.Closures;

public sealed record ClosureRequest(
    DateOnly? StartDate,
    DateOnly? EndDate,
    string? Reason);
