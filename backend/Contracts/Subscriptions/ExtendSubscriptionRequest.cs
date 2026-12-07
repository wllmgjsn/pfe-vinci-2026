namespace backend.Contracts.Subscriptions;

public sealed record ExtendSubscriptionRequest(DateOnly NewEndDate, string Reason);
