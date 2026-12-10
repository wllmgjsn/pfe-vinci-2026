namespace backend.Services;

public enum StaffAccountStatusUpdateStatus
{
    Updated,
    NotFound,
    CannotDeactivateSelf,
    CannotDeactivateLastAdmin,
    ConcurrentUpdate
}

public sealed record StaffAccountStatusUpdateResult(StaffAccountStatusUpdateStatus Status);
