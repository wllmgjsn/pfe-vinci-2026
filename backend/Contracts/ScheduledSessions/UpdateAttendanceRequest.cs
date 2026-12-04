namespace backend.Contracts.ScheduledSessions;

public enum AttendanceStatus
{
    Present,
    Absent
}

public record UpdateAttendanceRequest(AttendanceStatus Status);
