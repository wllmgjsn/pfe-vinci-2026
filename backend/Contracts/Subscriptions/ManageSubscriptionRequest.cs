namespace backend.Contracts.Subscriptions;

public sealed record UpdateSubscriptionRequest(DateOnly? BaseEndDate, string? Reason);

public sealed record RemoveSubscriptionRequest(string? Reason);
