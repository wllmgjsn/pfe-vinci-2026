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
    decimal? SingleSessionPrice = null);

