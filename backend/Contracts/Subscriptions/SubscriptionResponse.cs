using backend.Models;

namespace backend.Contracts.Subscriptions;

public record SubscriptionResponse(
    int Id,
    ActivityType ActivityType,
    string PlanName,
    SubscriptionStatus Status,
    DateOnly? StartDate,
    DateOnly? EndDate,
    int SessionCount,
    int RemainingSessions,
    int ValidityDuration);
