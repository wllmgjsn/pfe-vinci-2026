namespace backend.Models;

public class Session
{
    /// <summary>Durée d'une séance, en minutes. Un seul bassin : deux séances ne peuvent pas se chevaucher.</summary>
    public const int DurationMinutes = 45;

    /// <summary>Nombre de places proposé par défaut pour une nouvelle séance.</summary>
    public const int DefaultMaxParticipants = 16;

    /// <summary>Une séance avec ce nombre d'inscrits ou moins est annulée automatiquement (UC50).</summary>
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