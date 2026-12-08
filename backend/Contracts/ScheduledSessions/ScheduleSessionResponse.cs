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
    // Unused one-offs (their reservation was cancelled) that can pay for this session:
    // the one to use first, and how many there are.
    int? ReusableSingleSessionId = null,
    int ReusableSingleSessionCount = 0);

