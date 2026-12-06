using backend.Models;

namespace backend.Contracts.Planning;

public sealed record PlannedSession(
    ActivityType ActivityType,
    DateTime StartsAt,
    int MaxParticipants,
    int? TimeSlotId);
