namespace backend.Services;

public enum CancelClientReservationStatus
{
    Cancelled,
    ConfirmationRequired,
    SessionNotFound,
    ReservationNotFound,
    AlreadyCancelled,
    SessionUnavailable
}

public sealed record CancelClientReservationResult(
    CancelClientReservationStatus Status,
    bool CreditRestored = false);
