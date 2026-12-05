namespace backend.Contracts.Subscriptions;

public sealed record PaymentResponse(
    int SubscriptionId,
    string Status,
    DateOnly? StartDate,
    DateOnly? EndDate);