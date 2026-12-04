namespace backend.Services;

public enum CancelSessionStatus
{
    Cancelled,
    SessionNotFound,
    SessionAlreadyCancelled,
    SessionStarted,
    InvalidReason
}

public sealed record CancelSessionResult(CancelSessionStatus Status);
