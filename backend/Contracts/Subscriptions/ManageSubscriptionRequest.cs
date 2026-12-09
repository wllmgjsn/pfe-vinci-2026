namespace backend.Contracts.Subscriptions;

public sealed record UpdateSubscriptionRequest(int? SessionsUsed, DateOnly? StartDate, DateOnly? EndDate, string? Reason);

public sealed record RemoveSubscriptionRequest(string? Reason);
