namespace backend.Contracts.Planning;

public sealed record PlanningProposalResponse(
    DateOnly From,
    DateOnly To,
    List<PlanningClosure> Closures,
    List<PlannedSession> Sessions);
