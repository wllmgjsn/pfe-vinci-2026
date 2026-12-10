using backend.Models;

namespace backend.Contracts.Reservations;

public sealed record ReservationHistoryResponse(
    int SessionId,
    DateTime StartsAt,
    ActivityType ActivityType,
    ReservationStatus Status,
    string PlanName,
    // null = no justification; false/true once the staff has decided.
    bool? JustificationAccepted = null,
    bool HasJustification = false,
    bool HasProof = false);
