namespace backend.Contracts.ScheduledSessions;

public record ScheduleSessionResponse(
    int Id,
    string ActivityType,
    DateTime StartsAt,
    int MaxParticipants,
    int RemainingPlaces,
    string Status,
    string? CancellationReason,
    bool IsBooked = false,
    string? BookingBlockReason = null,
    decimal? SingleSessionPrice = null,
    // true: the client must confirm which subscription gets its period set or moved.
    bool NeedsSubscriptionChoice = false,
    string? BookingWarning = null,
    // An unused one-off (its reservation was cancelled) that can pay for this session.
    int? ReusableSingleSessionId = null);

