namespace backend.Contracts.Reservations;

public sealed record BookingRequest(int? SubscriptionId = null);

// StartDate and EndDate: the period once booked. CurrentStartDate: null for a pack never used.
public sealed record BookingOption(
    int SubscriptionId,
    string PlanName,
    int RemainingSessions,
    DateOnly StartDate,
    DateOnly EndDate,
    DateOnly? CurrentStartDate);

public sealed record UnavailableSubscription(int SubscriptionId, string PlanName, string Reason);

public sealed record BookingOptionsResponse(
    IReadOnlyList<BookingOption> Options,
    IReadOnlyList<UnavailableSubscription> Unavailable);
