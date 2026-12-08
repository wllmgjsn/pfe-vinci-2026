using backend.Models;

namespace backend.Contracts.Reservations;

public sealed record ReservationHistoryResponse(
    int SessionId,
    DateTime StartsAt,
    ActivityType ActivityType,
    ReservationStatus Status,
    string PlanName);
