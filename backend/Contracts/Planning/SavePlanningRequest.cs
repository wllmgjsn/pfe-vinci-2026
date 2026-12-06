namespace backend.Contracts.Planning;

public sealed record SavePlanningRequest(
    DateOnly? From,
    DateOnly? To,
    List<PlannedSession>? Sessions);
