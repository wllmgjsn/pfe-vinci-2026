namespace backend.Contracts.Subscriptions;

// In the order of purchase; the same plan can appear several times.
public sealed record CashSaleRequest(IReadOnlyList<int>? PlanIds);
