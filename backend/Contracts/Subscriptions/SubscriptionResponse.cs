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
    int ValidityDuration,
    // Start (UTC) of the session booked with a one-off; null for a pack or without a booking.
    DateTime? SessionStartsAt,
    // Days still bookable with a pack that has reservations but has not started.
    DateOnly? BookableFrom = null,
    DateOnly? BookableUntil = null,
    // Days of closure already included in EndDate.
    int ClosureDays = 0,
    IReadOnlyList<SubscriptionActivityBalance>? ActivityBalances = null);

public sealed record SubscriptionActivityBalance(
    ActivityType ActivityType,
    int SessionCount,
    int RemainingSessions);
