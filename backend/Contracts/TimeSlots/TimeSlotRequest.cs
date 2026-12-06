using backend.Models;

namespace backend.Contracts.TimeSlots;

public sealed record TimeSlotRequest(
    ActivityType? ActivityType,
    DayOfWeek? DayOfWeek,
    string? StartTime);
