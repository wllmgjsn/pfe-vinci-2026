namespace backend.Models;

public class Session
{
    /// <summary>Session duration in minutes. The centre has one pool, so sessions cannot overlap.</summary>
    public const int DurationMinutes = 45;

    /// <summary>Default number of places for a new session.</summary>
    public const int DefaultMaxParticipants = 16;

    /// <summary>Sessions with this many participants or fewer are cancelled automatically (UC50).</summary>
    public const int MaxParticipantsForAutoCancellation = 6;

    public int Id { get; set; }
    public ActivityType ActivityType { get; set; }
    public DateTime StartsAt { get; set; }               // date + time, always stored in UTC
    public int MaxParticipants { get; set; } = DefaultMaxParticipants;
    public SessionStatus Status { get; set; } = SessionStatus.Scheduled;
    public string? CancellationReason { get; set; }      // e.g. chlorine issue, too few participants

    public int? TimeSlotId { get; set; }                 // null for a one-off session created by hand
    public TimeSlot? TimeSlot { get; set; }


    public List<Reservation> Reservations { get; set; } = [];
}