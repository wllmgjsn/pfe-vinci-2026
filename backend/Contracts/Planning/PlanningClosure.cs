namespace backend.Contracts.Planning;

public sealed record PlanningClosure(
    DateOnly StartDate,
    DateOnly EndDate,
    string? Reason);
