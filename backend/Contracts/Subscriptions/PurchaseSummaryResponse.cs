namespace backend.Contracts.Subscriptions;

// No dates: the validity starts with the first booked session.
public sealed record PurchaseSummaryResponse(
    int? SubscriptionId,
    int PlanId,
    string PlanName,
    decimal Price,
    int SessionCount,
    int ValidityDuration,
    string DurationUnit);