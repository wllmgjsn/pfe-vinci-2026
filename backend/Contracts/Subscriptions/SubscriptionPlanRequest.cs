using backend.Models;

namespace backend.Contracts.Subscriptions;

public sealed record SubscriptionPlanRequest(
    ActivityType ActivityType,
    string Name,
    decimal Price,
    int SessionCount,
    int ValidityDuration,
    DurationUnit DurationUnit,
    ActivityType? SecondaryActivityType = null,
    int SecondarySessionCount = 0);
