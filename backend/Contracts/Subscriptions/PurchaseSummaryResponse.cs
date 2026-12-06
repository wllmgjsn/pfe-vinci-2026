namespace backend.Contracts.Subscriptions;

// For a waiting pack (IsQueued), the dates are the latest possible ones.
public sealed record PurchaseSummaryResponse(
    int? SubscriptionId,
    int PlanId,
    string PlanName,
    decimal Price,
    int SessionCount,
    bool IsQueued,
    DateOnly StartDate,
    DateOnly EndDate);