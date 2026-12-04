namespace backend.Services;

public enum RemoveClientFromSessionStatus
{
    Removed,
    SessionNotFound,
    SessionUnavailable,
    ReservationNotFound,
    ReservationAlreadyCancelled,
    AttendanceAlreadyRecorded
}

public sealed record RemoveClientFromSessionResult(RemoveClientFromSessionStatus Status);
