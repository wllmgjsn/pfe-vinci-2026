namespace backend.Contracts.Subscriptions;

// SessionDate is only used for a one-off session.
public sealed record PurchaseSubscriptionRequest(int PlanId, DateOnly? SessionDate);