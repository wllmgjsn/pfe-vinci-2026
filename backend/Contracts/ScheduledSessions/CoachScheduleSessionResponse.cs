using backend.Models;

namespace backend.Contracts.ScheduledSessions;

public record CoachScheduleSessionResponse(
    int Id,
    ActivityType ActivityType,
    DateTime StartsAt,
    SessionStatus Status,
    int MaxParticipants,
    int RegisteredCount);
