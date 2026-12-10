namespace backend.Services;

public sealed record SavePlanningResult(
    int Created = 0,
    string? Error = null,
    bool IsConflict = false);
